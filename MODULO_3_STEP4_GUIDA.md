# Guida Completa — Modulo 3, Step 4 (`ExerciseConfig` & `ExerciseEvaluator`)

File previsti nel progetto:
- `Assets/Scripts/Math/ExerciseConfig.cs` (`ScriptableObject`)
- `Assets/Scripts/Math/ExerciseEvaluator.cs` (`MonoBehaviour`)

---

## 1. Obiettivo dello Step 4

Lo Step 4 è il **pezzo finale del Modulo 3**: unisce tutto ciò che abbiamo costruito negli Step 1–3 (`AnimatorPoseExtractor`, `PoseMathUtils`, `JitterTracker`, `RepCounterFSM`) dentro un'unica architettura pulita, configurabile da Inspector e protetta, pronta per collegarsi ai Moduli 2 (AI) e 4 (AR / Ghost / UI).

Una volta testato lo Step 4, potremo rimuovere lo script temporaneo `Step2MathTester.cs`.

---

## 2. File 1 — `ExerciseConfig.cs` (`ScriptableObject`)

### 2.1 Cos'è uno `ScriptableObject` e perché lo usiamo
In Unity, uno **`ScriptableObject`** è un contenitore di dati salvato come file asset nel progetto (es. `Assets/Configs/Config_AirSquat.asset`), **non** legato a un singolo GameObject nella scena:
- **Separa i dati dal codice**: per tarare le soglie dello Squat o aggiungere un nuovo esercizio non tocchi una riga di C#.
- **Sicuro / Read-Only a runtime**: tutti i campi sono `[SerializeField] private`, esposti solo tramite proprietà in sola lettura (`=>` e `IReadOnlyList<AngleRule>`). Gli altri moduli possono **leggere** le regole ma **non modificarle**.
- **Creazione in 2 clic in Unity**: grazie all'attributo `[CreateAssetMenu]`, fai tasto destro nella finestra *Project* → **Create → RehabTrainer → Exercise Config**.

### 2.2 Cosa contiene ogni `ExerciseConfig`
1. **Identità esercizio**: `ExerciseType exerciseType` (`AirSquat`, `PushUp`, `Plank`, `Situps`, `KettlebellSwing`, `Snatch`).
2. **Parametri per `RepCounterFSM`**:
   - Terna articolare primaria (`primaryJointA`, `primaryJointB`, `primaryJointC`, es. `LeftHip – LeftKnee – LeftAnkle`).
   - `startThresholdDeg` (es. `155°`), `peakThresholdDeg` (es. `105°`), `minValidMatchPercent` (`75%`).
   - `isHoldExercise` (`true` solo per Plank) e `invertDirection` (`true` per Kettlebell Swing).
3. **Regole Angolari (`AngleRule[]`)**: lista di angoli da controllare in parallelo, ciascuno con:
   - Terna `(jointA, jointB, jointC)`
   - `toleranceDeg` (es. `±15°` rispetto al fantasma)
   - `fallbackTargetDeg` (usato solo se l'avatar fantasma non è attivo, es. `180°` per la schiena nel Plank)
   - `errorMessage` in italiano (es. `"Ginocchio fuori allineamento"`, `"Tieni la schiena dritta"`).
4. **Soglie spaziali e scoring**:
   - `jointDeviationToleranceMm` (es. `100 mm`) — oltre questa distanza il singolo giunto viene segnalato in errore.
   - `maxDeviationMm` (`200 mm`) e `maxAngleErrorDeg` (`45°`) — fondo scala per `ComputeMatchPercent`.
5. **Preset automatici di default**: una funzione interna fornisce subito parametri sensati per tutti e 6 gli esercizi anche se non hai ancora creato gli asset `.asset` su disco.

---

## 3. File 2 — `ExerciseEvaluator.cs` (`MonoBehaviour`)

È il **"cervello" del Modulo 3** e l'unico componente con cui dovranno dialogare i tuoi compagni di team.

### 3.1 Pipeline eseguita a ogni frame (`EvaluatePose(PoseFrame userFrame)`)
```text
userFrame (da MockPoseProvider o Modulo 2 AI)
   │
   ├── 1. Se !IsValid → reset JitterTracker, messaggio "Posizionati davanti alla camera"
   ├── 2. Estrae ghostFrame da ghostAnimator (Y Bot o X Bot) via AnimatorPoseExtractor
   ├── 3. Valuta tutte le AngleRule dell'esercizio → meanAngleErrorDeg + eventuale errore angolare
   ├── 4. PoseMathUtils.ComputeHipCenteredDeviationMm(...) → meanDeviationMm, worstJoint, correctionDir
   ├── 5. PoseMathUtils.ComputeMatchPercent(...) → matchPercent (0..100%)
   ├── 6. JitterTracker.Update(userFrame) → spatialJitterMm
   ├── 7. RepCounterFSM.Update(primaryAngle, matchPercent, dt) → repCount, stato FSM
   ├── 8. Compila ExerciseFeedback (hasError, errorJoint, errorWorldPos, correctionDir, message)
   ├── 9. Aggiorna Shader Ghost (_ErrorPos, _ErrorWeight) se ghostMaterial è assegnato
   └── 10. Lancia evento OnFeedbackUpdated?.Invoke(currentFeedback) verso Modulo 4 (UI / AR)
```

### 3.2 Controllo diretto dello Shader Ghost (`ghostOverlay.mat`)
Nel vostro [Ghost.shadergraph](file:///c:/Users/arion/Documents/UnityProject/Rehab%20TrA.I.ner/Assets/Material/Ghost.shadergraph) avete esposto le proprietà `_ErrorPos` e `_ErrorWeight`:
- `ExerciseEvaluator` converte i nomi in ID numerici una sola volta all'avvio tramite **`Shader.PropertyToID("_ErrorPos")`** e **`Shader.PropertyToID("_ErrorWeight")`** (best practice Unity per evitare allocazioni di stringhe ogni frame).
- Quando `hasError == true`: imposta `_ErrorPos` sulla posizione del giunto del fantasma (o dell'utente) e `_ErrorWeight = 1f` → la zona corrispondente del fantasma si illumina di **Rosso**!
- Quando `hasError == false`: riporta `_ErrorWeight = 0f` → il fantasma torna **Verde**!

### 3.3 API Pubblica sicura per Moduli 2 e 4
Tutto lo stato interno (`RepCounterFSM`, `JitterTracker`, `currentFeedback`) è `private` / in sola lettura; dall'esterno gli altri moduli usano solo questi 5 punti di contatto puliti:
- `public event Action<ExerciseFeedback> OnFeedbackUpdated;` *(Modulo 4 si iscrive per aggiornare UI e freccia 3D)*
- `public ExerciseFeedback CurrentFeedback { get; }` *(lettura in sola lettura)*
- `public void EvaluatePose(PoseFrame userFrame)` *(Modulo 2 passa qui il frame AI)*
- `public void SetExercise(ExerciseType type)` / `SetExercise(ExerciseConfig config)` *(Modulo 4 cambia esercizio da menu)*
- `public void SetGhostAnimator(Animator newGhostAnimator, Material newGhostMaterial = null)` *(Modulo 4 cambia avatar **Y Bot ↔ X Bot** al volo!)*
- `public void ResetSession()` *(azzera contatore reps, FSM e jitter)*

### 3.4 Isolamento finale opzionale (`.asmdef`)
Quando integrerete i 3 branch su `main`, potrete aggiungere un file `Assets/Scripts/Math/RehabTrainer.Math.asmdef` e cambiare i metodi interni (`Configure`, `Update` di `RepCounterFSM` / `JitterTracker`) da `public` a `internal`, così nessun altro modulo potrà mai toccarli per sbaglio.

---

## 4. Documentazione Ufficiale

- **Unity `ScriptableObject` (Manuale)**: https://docs.unity3d.com/Manual/class-ScriptableObject.html
- **Unity `CreateAssetMenuAttribute`**: https://docs.unity3d.com/ScriptReference/CreateAssetMenuAttribute.html
- **Unity `Shader.PropertyToID` & `Material.SetVector` / `SetFloat`**: https://docs.unity3d.com/ScriptReference/Shader.PropertyToID.html
- **Unity Assembly Definitions (`.asmdef`)**: https://docs.unity3d.com/Manual/assembly-definition-files.html
- **Microsoft C# Events & `Action<T>`**: https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/events/

---

## 5. Video Tutorial Consigliati

- **ScriptableObjects in Unity (spiegazione chiara e pratica)** — *Brackeys / Code Monkey*:  
  https://www.youtube.com/results?search_query=Unity+ScriptableObject+tutorial+Brackeys+Code+Monkey
- **C# Events & `Action<T>` in Unity per comunicare tra moduli** — *Code Monkey*:  
  https://www.youtube.com/results?search_query=Unity+C%23+Events+Action+tutorial+Code+Monkey
- **Modificare proprietà di Shader Graph da codice C# (`SetFloat`, `SetVector`)**:  
  https://www.youtube.com/results?search_query=Unity+change+Shader+Graph+properties+from+C%23+script
- **Assembly Definitions (`.asmdef`) in Unity per team e sicurezza del codice**:  
  https://www.youtube.com/results?search_query=Unity+Assembly+Definitions+asmdef+tutorial
