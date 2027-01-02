# Documentazione Tecnica e Funzionale — Rehab TrA.I.ner

**Rehab TrA.I.ner** è un'applicazione mobile in **Realtà Aumentata (AR)** e **Intelligenza Artificiale on-device** sviluppata in **Unity 6** per assistere i pazienti nell'esecuzione autonoma e sicura di esercizi di riabilitazione motoria e fitness. L'applicazione traccia il corpo dell'utente in tempo reale tramite la fotocamera dello smartphone (senza sensori indossabili né cloud esterno), valuta la biomeccanica del movimento in 3D, conta automaticamente ripetizioni e secondi di tenuta isometrica, fornisce correzioni posturali visive immediate e genera report clinici esportabili per il fisioterapista.

> [!IMPORTANT]
> **Privacy & Esecuzione Locale**: tutta l'inferenza neurale (BlazePose a due stadi) viene eseguita interamente in locale sulla GPU/CPU del dispositivo tramite **Unity AI Inference Engine (Sentis)**. Nessun flusso video o dato biometrico viene inviato a server esterni.

---

## 1. Stack Tecnologico e Dipendenze

| Componente | Versione / Dettaglio | File nel Repository |
| :--- | :--- | :--- |
| **Motore Grafico** | Unity `6000.3.27f2` (Unity 6) | [`ProjectSettings/ProjectVersion.txt`](../ProjectSettings/ProjectVersion.txt) |
| **Render Pipeline** | Universal Render Pipeline (URP) `17.3.0` | [`Packages/manifest.json`](../Packages/manifest.json) |
| **Inferenza AI On-Device** | `com.unity.ai.inference` `2.6.1` (ONNX / Sentis) | [`Packages/manifest.json`](../Packages/manifest.json) |
| **Realtà Aumentata** | AR Foundation `6.3.5` + Google ARCore XR Plugin `6.3.5` | [`Packages/manifest.json`](../Packages/manifest.json) |
| **Notifiche Native Mobile** | `com.unity.mobile.notifications` `2.4.2` (Android & iOS) | [`Packages/manifest.json`](../Packages/manifest.json) |
| **Input & UI** | Input System `1.20.1`, uGUI `2.0.0`, TextMesh Pro | [`Packages/manifest.json`](../Packages/manifest.json) |
| **Animazione 3D** | Humanoid Rigging (`Y Bot` maschile, `X Bot` femminile) + Animation Rigging `1.4.1` | [`Assets/Characters/`](../Assets/Characters), [`Assets/Animation/`](../Assets/Animation) |

---

## 2. Architettura del Sistema e Flusso Dati

Il codice sorgente in [`Assets/Scripts/`](../Assets/Scripts) è organizzato in **quattro namespace disaccoppiati**, orchestrati a runtime dal ponte centrale [`MathToARBridge.cs`](../Assets/Scripts/Math/MathToARBridge.cs):

1. **`RehabTrainer.Core`**: contratti dati condivisi (`PoseFrame`, `ExerciseFeedback`, `PoseLandmark`, `ExerciseType`).
2. **`RehabTrainer.AI` (Moduli 1 & 2)**: acquisizione frame fotocamera, preprocessing GPU, inferenza BlazePose a due stadi e filtraggio anti-jitter $1\text{€}$.
3. **`RehabTrainer.Math` (Modulo 3)**: libreria cinematica di riferimento *phase-matched*, valutazione biomeccanica 3D, controllo simmetria, FSM di conteggio e benchmark.
4. **`RehabTrainer.AR_UI` (Modulo 4)**: ancoraggio AR, avatar 3D Ghost / Full-Body Mirror, scheletro 3D, freccia correttiva 3D, UI completa, onboarding, notifiche locali ed esportazione report.

```mermaid
flowchart LR
    subgraph Input["Modulo 1: Input Video"]
        CAM["CameraFrameProvider (ARCamera / WebCam / Video)"]
        SHD["BlazePosePreprocess.shader (Orientamento + Letterbox 512x512)"]
        CAM --> SHD
    end

    subgraph AI["Modulo 2: AI Pose Pipeline"]
        DET["Stage 1: pose_detection.onnx (224x224 -> Rotated ROI)"]
        LMK["Stage 2: pose_landmarks_detector_lite.onnx (256x256 -> 33 Keypoint 3D)"]
        FLT["OneEuroPoseFilter (Smoothing Adattivo 1 Euro)"]
        PPC["PosePipelineController"]
        SHD --> DET --> LMK --> FLT --> PPC
    end

    subgraph Math["Modulo 3: Motore Matematico 3D"]
        REF["ReferenceMotionLibrary (48 Pose Campionate per Esercizio)"]
        EVAL["ExerciseEvaluator (Phase-Matched + Simmetria)"]
        FSM["RepCounterFSM (Isteresi + Rolling Median 5-frame)"]
        BRG["MathToARBridge"]
        PPC -- "PoseFrame (33 landmark)" --> BRG
        BRG --> EVAL
        REF --> EVAL
        EVAL <--> FSM
    end

    subgraph ARUI["Modulo 4: AR, 3D Feedback & UI"]
        GHOST["GhostController + FullBodyAvatarDriver"]
        SKEL["SkeletonVisualizer (33 Nodi + LineRenderer)"]
        ARR["CorrectionArrowController (Freccia 3D URP)"]
        UI["WorkoutUIManager + Onboarding + Notifiche"]
        EVAL -- "ExerciseFeedback" --> BRG
        BRG --> GHOST
        BRG --> SKEL
        BRG --> ARR
        BRG <--> UI
    end
```

### Contratti Dati Core (`Assets/Scripts/Core`)
- **[`PoseFrame.cs`](../Assets/Scripts/Core/PoseFrame.cs)**: struct emessa a ogni frame valutato dalla pipeline AI. Contiene i **33 landmark anatomici BlazePose** (`enum PoseLandmark`, dal naso alle punte dei piedi) espressi in coordinate 3D metriche (`Vector3[] landmarks`), i punteggi di visibilità/confidenza `[0..1]` (`float[] visibility`), il flag `isDetected`, la latenza di inferenza in millisecondi (`inferenceTimeMs`) e il backend attivo (`usedGpu`).
- **[`ExerciseFeedback.cs`](../Assets/Scripts/Core/ExerciseFeedback.cs)**: struct prodotta dal motore matematico a ogni frame. Contiene l'esercizio attivo (`ExerciseType`), ripetizioni valide (`repCount`), accuratezza posturale `matchPercent` (`0..100%`), deviazione media in millimetri (`meanDeviationMm`), errore angolare medio in gradi (`meanAngleErrorDeg`), jitter spaziale (`spatialJitterMm`), eventuale articolazione fuori tolleranza (`hasError`, `errorJoint`, `errorWorldPos`), vettore 3D normalizzato verso la postura corretta (`correctionDir`) e messaggio testuale in italiano (`message`).

---

## 3. Moduli 1 & 2 — Pipeline AI di Stima della Posa (`Assets/Scripts/AI`)

### 3.1 Acquisizione Unificata e Preprocessing GPU
- **[`CameraFrameProvider.cs`](../Assets/Scripts/AI/CameraFrameProvider.cs)** gestisce in modo trasparente quattro sorgenti video (`InputSourceMode.Auto`):
  1. `ARCameraManager` su dispositivi Android con ARCore attivo;
  2. `WebCamTexture` per webcam PC in Editor e per il passaggio dinamico tra fotocamera frontale e posteriore (**Flip Camera**);
  3. `VideoClip` o `Texture` statica per test ripetibili senza webcam fisica.
- Corregge rotazione sensore, aspect ratio e mirroring orizzontale (modalità selfie) direttamente su GPU tramite lo shader [`BlazePosePreprocess.shader`](../Assets/Scripts/AI/Shaders/BlazePosePreprocess.shader), producendo una `RenderTexture` quadrata *letterboxed* (`512×512`) senza distorsioni geometriche.

### 3.2 Inferenza BlazePose a Due Stadi
- **[`BlazePoseEstimator.cs`](../Assets/Scripts/AI/BlazePoseEstimator.cs)** & **[`BlazePoseAnchors.cs`](../Assets/Scripts/AI/BlazePoseAnchors.cs)** compilano tramite `FunctionalGraph` i due modelli presenti in [`Assets/ONNX/`](../Assets/ONNX):
  - **Stage 1 (`pose_detection.onnx`, input `224×224` NHWC normalizzato `[-1, 1]`)**: rilevatore SSD full-body che individua la persona e calcola una **ROI (Region of Interest) ruotata** centrata sul corpo.
  - **Stage 2 (`pose_landmarks_detector_lite.onnx`, input `256×256` NHWC normalizzato `[0, 1]`)**: estrae dalla crop ruotata i **33 keypoint 3D in metri** (hip-centered), le coordinate 2D normalizzate e il punteggio di presenza posa *(le uscite non necessarie di segmentazione e heatmap vengono potate dal grafo in fase di compilazione per massimizzare le prestazioni)*.
- **Ottimizzazioni Mobile**:
  - **Inter-Frame ROI Tracking**: quando la persona è tracciata con confidenza sufficiente, la ROI del frame successivo viene derivata direttamente dai keypoint del frame precedente, evitando di eseguire lo Stage 1 a ogni frame.
  - **Async GPU Readback**: stato asincrono non bloccante (`ReadbackRequest`) che elimina gli stalli CPU↔GPU, mantenendo il rendering fotocamera e la UI a **60 FPS** su smartphone con frequenza AI limitata di default a `22 Hz` (`mobileMaxAiFps`) e messa in pausa automatica (`IsInferencePaused`) quando l'utente apre menu o tutorial.

### 3.3 Filtro Adattivo Anti-Jitter ($1\text{€}$ Filter) e World Alignment
- **[`OneEuroPoseFilter.cs`](../Assets/Scripts/AI/OneEuroPoseFilter.cs)** implementa il filtro passa-basso adattivo di Casiez et al. su ciascuna coordinata 3D e 2D dei 33 landmark, regolando dinamicamente la frequenza di taglio $f_c$ in base alla velocità istantanea $|\dot{x}|$:

$$f_c = f_{c,\min} + \beta |\dot{x}|$$

  In questo modo sopprime il tremolio ad alta frequenza durante le tenute isometriche (es. *Plank*, *Glute Bridge*), azzerando al contempo il ritardo durante i gesti rapidi (es. *Kettlebell Swing*, *Snatch*). I landmark temporaneamente occlusi (`visibility < 0.15`) vengono reinizializzati per evitare derive.
- **[`PosePipelineController.cs`](../Assets/Scripts/AI/PosePipelineController.cs)** orchestra l'intera catena con buffer pre-allocati (*zero heap allocation per frame*) e mappa i keypoint nello spazio mondo 3D ancorando automaticamente il punto più basso visibile al piano del pavimento (`autoGroundToFloor`).
- **[`TestAIDebugView.cs`](../Assets/Scripts/AI/TestAIDebugView.cs)** e lo script Editor [`BuildTestAIScene.cs`](../Assets/Scripts/AI/Editor/BuildTestAIScene.cs) forniscono la scena diagnostica `Test_AI.unity` per ispezionare feed quadrato, crop ROI `256×256` e telemetria dell'inferenza.

---

## 4. Modulo 3 — Motore Matematico 3D e Conteggio Ripetizioni (`Assets/Scripts/Math`)

### 4.1 Valutazione Indipendente dalla Velocità (*Phase-Matched Evaluation*)
In ambito riabilitativo il paziente non deve essere costretto a inseguire la velocità fissa di un'animazione:
- **[`ReferenceMotionLibrary.cs`](../Assets/Scripts/Math/ReferenceMotionLibrary.cs)** & **[`AnimatorPoseExtractor.cs`](../Assets/Scripts/Math/AnimatorPoseExtractor.cs)** campionano in memoria `48` pose ideali dall'`Animator` dell'avatar di riferimento (`Y Bot` / `X Bot`), normalizzandole rispetto alla lunghezza del busto (`0.50 m`) e a un sistema di riferimento solidale al corpo (sia verticale sia orizzontale per esercizi a terra).
- **[`ExerciseEvaluator.cs`](../Assets/Scripts/Math/ExerciseEvaluator.cs)** & **[`PoseMathUtils.cs`](../Assets/Scripts/Math/PoseMathUtils.cs)** individuano a ogni frame il campione ideale corrispondente alla **profondità attuale del movimento dell'utente** (`UserPhase01` in `[0, 1]`), calcolando:
  - scostamento euclideo medio in millimetri (con peso ridotto `0.50` sull'asse `Z` monoculare più rumoroso);
  - violazioni delle regole angolari biomeccaniche (`AngleRule`);
  - **controllo di simmetria bilaterale** sinistra/destra (attivato solo quando entrambi i lati superano `symmetryMinVisibility = 0.75`, evitando falsi positivi nelle inquadrature di profilo).

### 4.2 Macchina a Stati Finiti per le Ripetizioni (`RepCounterFSM`)
**[`RepCounterFSM.cs`](../Assets/Scripts/Math/RepCounterFSM.cs)** filtra l'angolo articolare primario e il `matchPercent` con una **Rolling Median a 5 frame** (immune agli spike singoli) e gestisce sia gli esercizi dinamici con isteresi a doppia soglia sia gli esercizi isometrici a tempo reale:

```mermaid
stateDiagram-v2
    [*] --> Start : Esercizio Dinamico
    [*] --> Holding : Esercizio Isometrico (isHoldExercise)

    Start --> MovingToPeak : Superata soglia Start
    MovingToPeak --> Peak : Raggiunta PeakThresholdDeg
    MovingToPeak --> Start : Ritorno precoce (ShallowRepJustDetected)
    Peak --> ReturningToStart : Inizio ritorno verso Start
    ReturningToStart --> Start : Tornato a StartThresholdDeg (Valida mediana Match% >= Soglia)

    Holding --> Holding : Match% >= Soglia (+deltaTime secondi reali in hold)
```

- Se la mediana del `matchPercent` sull'intera ripetizione è inferiore alla soglia minima (configurabile dallo slider **Soglia Postura Ottimale** nelle Impostazioni, default `75%` / `70%`), la ripetizione viene **rifiutata** (`RepJustRejected`) spiegando all'utente come migliorare.
- Se l'utente accenna il movimento ma risale prima del picco, viene segnalata una **ripetizione incompleta** (`ShallowRepJustDetected`, es. *"Scendi più in profondità"*).

### 4.3 Catalogo dei 10 Esercizi Riabilitativi e Fitness
Tutti i preset biomeccanici sono definiti in [`ExerciseConfig.cs`](../Assets/Scripts/Math/ExerciseConfig.cs) (sovrascrivibili anche tramite asset `ScriptableObject`):

| Esercizio (`ExerciseType`) | Modalità | Giunto Primario (A–B–C) | Soglie FSM (Start → Peak) | Regole & Controlli Principali |
| :--- | :--- | :--- | :--- | :--- |
| **`AirSquat`** | Dinamico | Anca – Ginocchio – Caviglia | `152°` → `122°` | Simmetria ginocchia in discesa, controllo inclinazione schiena |
| **`PushUp`** | Dinamico | Spalla – Gomito – Polso | `145°` → `112°` | Simmetria gomiti in spinta, allineamento spalla-anca-caviglia (`175°`) |
| **`Plank`** | Isometrico (Hold) | Spalla – Anca – Caviglia | Tenuta `~160°–175°` | Allineamento bacino con spalle e caviglie senza inarcare la schiena |
| **`Situps`** | Dinamico | Spalla – Anca – Ginocchio | `132°` → `80°` | Flessione controllata del busto, stabilità ginocchia piegate a `~90°` |
| **`KettlebellSwing`** | Dinamico (Invertito) | Spalla – Anca – Ginocchio | `128°` → `160°` | Hip-hinge guidato dall'estensione d'anca e controllo flessione ginocchia |
| **`Snatch`** | Dinamico | Anca – Ginocchio – Caviglia | `152°` → `118°` | Allineamento ginocchia in spinta ed estensione completa braccio sopra la testa |
| **`Affondi`** | Dinamico (Multi-angolo D/S) | Anca – Ginocchio – Caviglia | `155°` → `126°` | Selezione lato Destro/Sinistro, controllo flessione ginocchio anteriore/posteriore |
| **`ChildPose`** | Isometrico (Hold) | Spalla – Anca – Ginocchio | Tenuta `~50°–55°` | Rilassamento lombare col busto verso le cosce e glutei vicini ai talloni |
| **`GluteBridge`** | Isometrico (Hold) | Spalla – Anca – Ginocchio | Tenuta `~170°–172°` | Estensione bacino allineato a spalle-ginocchia, ginocchia a `~90°` |
| **`KneesToChest`** | Isometrico (Hold) | Spalla – Anca – Ginocchio | Tenuta `~55°` | Scarico lombare supino con ginocchia raccolte al petto |

### 4.4 Ponte di Integrazione e Strumenti di Benchmark
- **[`MathToARBridge.cs`](../Assets/Scripts/Math/MathToARBridge.cs)** collega automaticamente `PosePipelineController`, `ExerciseEvaluator`, `WorkoutUIManager`, `GhostController`, `SkeletonVisualizer` e `CorrectionArrowController`. Se non è presente una fotocamera/pipeline AI attiva, effettua il fallback pulito su [`MockPoseProvider.cs`](../Assets/Scripts/Math/MockPoseProvider.cs). Renderizza inoltre lo sfondo webcam su un Quad 3D Unlit compatibile con URP 17 RenderGraph in Editor/Simulator.
- **[`JitterTracker.cs`](../Assets/Scripts/Math/JitterTracker.cs)** & **[`BenchmarkRecorder.cs`](../Assets/Scripts/Math/BenchmarkRecorder.cs)** misurano la stabilità spaziale in millimetri e permettono di registrare sessioni quantitative (attivabili con `F9` in Editor) esportando file CSV in `<ProjectRoot>/Benchmarks/` con statistiche `Mean / Min / Max / StdDev` di FPS, latenza AI, jitter, errore angolare e deviazione.

---

## 5. Modulo 4 — Realtà Aumentata, Feedback 3D e Flusso UI (`Assets/Scripts/AR_UI`)

### 5.1 Avvio Leggero e Gestione Scene
Secondo [`ProjectSettings/EditorBuildSettings.asset`](../ProjectSettings/EditorBuildSettings.asset):
1. **[`Assets/Scenes/Scene_Welcome.unity`](../Assets/Scenes/Scene_Welcome.unity) (Build Index 0)**: gestita da [`WelcomeScreenController.cs`](../Assets/Scripts/AR_UI/WelcomeScreenController.cs), mostra istantaneamente all'avvio una splash screen fluida in tema *AR Breeze* a 60 FPS mentre carica in modo asincrono `SceneAR_UI` e attende la compilazione dei modelli ONNX, dissolvendosi senza blocchi visibili.
2. **[`Assets/Scenes/SceneAR_UI.unity`](../Assets/Scenes/SceneAR_UI.unity) (Build Index 1)**: scena principale completa di XR Origin, pipeline AI, motore matematico, avatar 3D e interfaccia utente.

### 5.2 Visualizzazione AR e Feedback Biomeccanico 3D
- **[`ARAvatarAnchor.cs`](../Assets/Scripts/AR_UI/ARAvatarAnchor.cs)**: posiziona l'avatar sul pavimento reale tramite `ARRaycastManager` al tocco dello schermo (ignorando i tocchi sulla UI), ruotandolo verso la camera, con fallback su piano orizzontale virtuale in Unity Editor.
- **[`GhostController.cs`](../Assets/Scripts/AR_UI/GhostController.cs)** & **[`FullBodyAvatarDriver.cs`](../Assets/Scripts/AR_UI/FullBodyAvatarDriver.cs)**:
  - Selezionano automaticamente il modello `Y Bot` (Maschile) o `X Bot` (Femminile) dal profilo utente e applicano un'istanza runtime dello shader traslucido `Assets/Material/ghostOverlay.mat`, illuminando in rosso il raggio attorno all'articolazione errata (`_ErrorPos`, `_ErrorWeight`, `_ErrorRadius`).
  - Guidano in tempo reale **20 ossa Humanoid** direttamente dai landmark BlazePose (*Full-Body Mirror*), con stabilizzazione del vettore forward nelle viste di profilo (evitando flip a 180°), adattamento agli esercizi orizzontali, nascondimento pulito dopo `0.5s` di perdita tracking e pulsante **Ruota 90°**.
- **[`SkeletonVisualizer.cs`](../Assets/Scripts/AR_UI/SkeletonVisualizer.cs)**: disegna sfere articolari e `LineRenderer` anatomici con transizione cromatica morbida **Verde → Giallo → Rosso** sincronizzata con lo slider *Soglia Postura Ottimale*, scala dinamica in base alla distanza dalla camera e offset di profondità (`cameraForwardOffset`) per non compenetrare l'avatar.
- **[`CorrectionArrowController.cs`](../Assets/Scripts/AR_UI/CorrectionArrowController.cs)**: genera una freccia 3D procedurale pulsante compatibile URP (`_BaseColor`) posizionata sull'articolazione fuori tolleranza e orientata lungo `correctionDir` quando un errore posturale severo (`matchPercent <= 72%`) persiste per almeno `0.25s`.

### 5.3 Onboarding, Permessi Nativi e Notifiche Locali
- **[`OnboardingManager.cs`](../Assets/Scripts/AR_UI/OnboardingManager.cs)** & **[`UserProfileData.cs`](../Assets/Scripts/AR_UI/UserProfileData.cs)** guidano il primo accesso (e la modalità *Modifica Profilo*):
  1. **Profilo & Livello**: inserimento **Nome utente** (con iniziali dinamiche nel badge profilo), scelta **Livello riabilitazione** (*Iniziale*, *Intermedio*, *Avanzato* — che pre-imposta ripetizioni e secondi di hold consigliati) e genere dell'avatar (`M` / `F`).
  2. **Permesso Fotocamera Nativo**: richiesta reale di sistema `Permission.Camera` su Android (saltata automaticamente durante *Modifica Profilo* se già concessa).
  3. **Promemoria Allenamento**: selettore frequenza (`2x`, `3x`, `4x` a settimana o `Personalizzato` con i 7 pulsanti giorno `L, Ma, Me, G, V, S, D`), selettore orario (`ORE : MINUTI`) e richiesta permesso nativo `POST_NOTIFICATIONS` su Android 13+.
  4. **Aree di Riabilitazione**: selezione multipla su 8 distretti corporei (*Petto, Schiena, Braccia, Spalle, Addominali, Gambe, Glutei, Tutto il corpo*) arricchiti dalle icone anatomiche generate proceduralmente da [`RehabIconGenerator.cs`](../Assets/Scripts/AR_UI/RehabIconGenerator.cs), usate poi per evidenziare con una stella gli esercizi consigliati.
- **[`WorkoutNotificationScheduler.cs`](../Assets/Scripts/AR_UI/WorkoutNotificationScheduler.cs)** registra il canale Android ad alta priorità `rehab_trainer_reminders` e schedula notifiche locali settimanali ricorrenti su Android e iOS in corrispondenza dei giorni e dell'orario scelti.

### 5.4 Flusso Allenamento, Circuiti, Tutorial 3D e Report Fisioterapista
- **[`WorkoutUIManager.cs`](../Assets/Scripts/AR_UI/WorkoutUIManager.cs)** gestisce gli 11 stati dell'applicazione (`Home`, `ExerciseSelect`, `ExerciseSetup`, `CircuitStep`, `CircuitConfig`, `SavedCircuits`, `Profile`, `Results`, `Settings`, `Workout`, `Summary`):
  - **Home**: barra obiettivo settimanale e contatore **Streak** (giorni/costanza).
  - **Esercizio Singolo & Circuit Builder**: configurazione serie/ripetizioni (o *"Secondi in hold"* per gli isometrici) e recupero, oppure creazione e salvataggio di **circuiti multi-esercizio** personalizzati con più round.
  - **HUD Sessione Attiva**: fase *Pronto* + conto alla rovescia di 5 secondi, pulsante **Inverti Fotocamera** nella barra superiore, pulsante **Ruota 90°**, barra `Match %` in tempo reale, banner di feedback biomeccanico, effetti animati ([`UIAnimationFX.cs`](../Assets/Scripts/AR_UI/UIAnimationFX.cs), [`UIGradient.cs`](../Assets/Scripts/AR_UI/UIGradient.cs)) e adattamento automatico a notch/bordi smartphone ([`SafeAreaFitter.cs`](../Assets/Scripts/AR_UI/SafeAreaFitter.cs)).
  - **Modale Guida `?`** ([`ExerciseGuideModal.cs`](../Assets/Scripts/AR_UI/ExerciseGuideModal.cs)): scheda informativa multi-tab dell'esercizio con **preview 3D live dell'avatar ruotabile a 360°** su sfondo scuro ad alto contrasto (o video dimostrativo, se assegnato).
  - **Fine Sessione & Check-in Dolore VAS**: riepilogo performance con registrazione facoltativa del dolore percepito sulla scala clinica **VAS `0–10`**.
  - **Storico Risultati, Profilo & Esporta Report**: statistiche aggregate (*Sessioni, Costanza, Match Medio*), filtro per esercizio e funzione **Esporta Report** nel Profilo, che genera un file **CSV** completo delle sessioni più un riepilogo clinico condivisibile direttamente col fisioterapista tramite lo **Share Sheet nativo Android**.

---

## 6. Persistenza Dati e File Generati

Tutti i dati utente sono salvati localmente tramite `PlayerPrefs` (serializzati in JSON) o nella directory persistente dell'app:

| Dato / Funzione | Chiave `PlayerPrefs` / Percorso | Classe Responsabile |
| :--- | :--- | :--- |
| **Profilo Utente & Onboarding** | `RehabTrainer_UserProfile_v1` (JSON) | `UserProfileStore` in [`UserProfileData.cs`](../Assets/Scripts/AR_UI/UserProfileData.cs) |
| **Storico Sessioni & Dolore VAS** | `RehabTrainer_SessionHistory_v1` (JSON) | [`WorkoutUIManager.cs`](../Assets/Scripts/AR_UI/WorkoutUIManager.cs) |
| **Circuiti Salvati** | `RehabTrainer_SavedCircuits_v1` (JSON) | [`WorkoutUIManager.cs`](../Assets/Scripts/AR_UI/WorkoutUIManager.cs) |
| **Preferenze Visive & Soglia Match** | `RehabTrainer_ShowGhostAvatar_v3`, `RehabTrainer_ShowSkeleton`, `RehabTrainer_AudioFeedback`, `RehabTrainer_GreenThreshold` | [`WorkoutUIManager.cs`](../Assets/Scripts/AR_UI/WorkoutUIManager.cs) |
| **Report Fisioterapista (CSV)** | `Application.persistentDataPath` + Android Share Sheet (`Intent.ACTION_SEND`) | [`WorkoutUIManager.cs`](../Assets/Scripts/AR_UI/WorkoutUIManager.cs) |
| **Log Benchmark Prestazioni** | `<ProjectRoot>/Benchmarks/*.csv` | [`BenchmarkRecorder.cs`](../Assets/Scripts/Math/BenchmarkRecorder.cs) |

---

## 7. Struttura delle Cartelle del Progetto

```text
Rehab_TrA.I.ner/
├── Assets/
│   ├── Animation/          # Clip FBX/anim dei 10 esercizi + Animator Controller
│   ├── Characters/         # Modelli 3D Humanoid (Y Bot.fbx maschile, X Bot.fbx femminile)
│   ├── Editor/             # Utility Editor (BuildTestUI.cs, SetupAffondiAssets.cs, SetupIsometricPoseAssets.cs)
│   ├── Material/           # Materiali e shader Ghost traslucido (ghostOverlay.mat)
│   ├── ONNX/               # Reti neurali BlazePose (pose_detection.onnx, pose_landmarks_detector_lite.onnx)
│   ├── Scenes/             # Scene_Welcome.unity (0), SceneAR_UI.unity (1), Test_AI.unity
│   ├── Scripts/
│   │   ├── AI/             # Acquisizione camera, preprocessing shader, BlazePose ONNX, filtro 1€
│   │   ├── AR_UI/          # Ancoraggio AR, Ghost/FullBody driver, scheletro, freccia 3D, UI, notifiche
│   │   ├── Core/           # PoseFrame (33 landmark) ed ExerciseFeedback
│   │   └── Math/           # ReferenceMotionLibrary, ExerciseEvaluator, RepCounterFSM, Bridge, Benchmark
│   ├── Settings/           # Asset di configurazione URP 17 e XR/ARCore
│   └── XR/                 # Loader e profili di simulazione AR Foundation
├── Documentazione/         # README, Documentazione Tecnica, Demo e Presentazione PowerPoint
├── Packages/
│   └── manifest.json       # Dipendenze pacchetti Unity 6
└── ProjectSettings/        # Impostazioni progetto, scene di build e versione Editor (6000.3.27f2)
```

---

## 8. Guida Rapida per Test in Editor e Build Android

> [!TIP]
> **Test rapido su PC in Unity Editor**: apri `Assets/Scenes/SceneAR_UI.unity` (oppure `Scene_Welcome.unity` per testare anche il caricamento iniziale), imposta la vista **Simulator** in verticale (**Portrait**) e premi **Play**. Se hai una webcam collegata verrà usata automaticamente in tempo reale; in assenza di webcam il progetto passa in automatico al `MockPoseProvider` (o a una `VideoClip` di test assegnata su `CameraFrameProvider`). Premi **`F9`** durante l'esecuzione per avviare/fermare una registrazione CSV con `BenchmarkRecorder`.

### Checklist Build Android (APK / AAB)
1. Apri **File → Build Profiles** e verifica che la piattaforma attiva sia **Android**.
2. Controlla che nell'elenco scene siano spuntate nell'ordine:
   - `0`: `Assets/Scenes/Scene_Welcome.unity`
   - `1`: `Assets/Scenes/SceneAR_UI.unity`
3. Verifica in **Project Settings → XR Plug-in Management** (tab Android) che **Google ARCore** sia abilitato.
4. Verifica in **Project Settings → Player → Android → Other Settings**:
   - **Scripting Backend**: `IL2CPP`
   - **Target Architectures**: `ARM64`
   - **Minimum API Level**: Android 7.0+ (consigliato Android 8.0 / API 26+ per ARCore; supporto completo notifiche runtime su Android 13 / API 33+).
5. Collega lo smartphone Android via USB con *Debug USB* attivo e clicca **Build And Run**.
