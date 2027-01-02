# Rehab TrA.I.ner — Documentazione di Progetto

Benvenuto nella cartella **Documentazione** di **Rehab TrA.I.ner**, applicazione mobile in **Realtà Aumentata (AR)** e **Intelligenza Artificiale On-Device** sviluppata in **Unity 6 (`6000.3.27f2`)** per il supporto alla riabilitazione motoria domiciliare e al fitness assistito.

---

## Indice dei Contenuti

| Risorsa | Stato | Descrizione |
| :--- | :---: | :--- |
| [**Documentazione Tecnica e Funzionale**](./Documentazione_Tecnica.md) | Disponibile | Architettura modulare, pipeline AI BlazePose on-device, motore matematico 3D, FSM dei 10 esercizi, feedback AR/3D, flusso UI, notifiche e persistenza |
| **Video Demo** *(in arrivo)* | In preparazione | Dimostrazione pratica dell'applicazione in esecuzione (Onboarding, tracking AR/AI live, correzioni posturali 3D ed esportazione report) |
| **Presentazione PowerPoint** *(in arrivo)* | In preparazione | Slide di presentazione del progetto (`.pptx` / `.pdf`) |

---

## Sintesi del Progetto

**Rehab TrA.I.ner** trasforma la fotocamera dello smartphone in un assistente fisioterapico virtuale in tempo reale, senza sensori esterni né invio di dati al cloud:

- **AI Pose Estimation On-Device**: inferenza locale a due stadi (**BlazePose Detector + Landmarks Lite**) tramite *Unity AI Inference Engine* su GPU (`GPUCompute` con readback asincrono non bloccante) e filtro adattivo **$1\text{€}$ (One-Euro)** anti-jitter su 33 keypoint corporei 3D.
- **Valutazione Biomeccanica Phase-Matched**: confronto indipendente dalla velocità di esecuzione su 48 campioni normalizzati, controllo di simmetria bilaterale e macchina a stati finiti (**`RepCounterFSM`**) con filtro *Rolling Median* a 5 frame.
- **10 Esercizi Supportati**:
  - *Dinamici*: **Air Squat**, **Push-Up**, **Sit-Ups**, **Kettlebell Swing**, **Snatch**, **Affondi** *(multi-angolo Destra/Sinistra)*.
  - *Isometrici (a tempo reale di tenuta)*: **Plank**, **Child Pose**, **Glute Bridge**, **Knees to Chest**.
- **Feedback AR & 3D**: Avatar Humanoid (`Y Bot` / `X Bot`) con mirroring full-body ed evidenziazione shader degli errori, scheletro 3D dinamico Verde/Giallo/Rosso, freccia direzionale correttiva 3D e tutorial interattivo `?` con preview 3D orbitabile a 360°.
- **Monitoraggio Clinico**: onboarding con permessi nativi, promemoria settimanali reali (`com.unity.mobile.notifications`), circuiti personalizzati, scala del dolore **VAS (0–10)** a fine sessione ed **Esporta Report CSV** condivisibile col fisioterapista tramite Share Sheet Android.

---

## Avvio Rapido (Quick Start)

### 1. Requisiti
- **Unity Hub** con Editor **Unity `6000.3.27f2`**
- Modulo **Android Build Support** (SDK, NDK e OpenJDK inclusi in Unity Hub) per il deploy su smartphone ARCore
- **Git** (con Git LFS)

### 2. Clonazione del Progetto
```bash
git clone -b "AR-Foundation-&-UI" https://github.com/MarcoBattag/Rehab_TrA.I.ner.git
```

### 3. Apertura e Test in Unity
1. Apri **Unity Hub** → **Add → Add project from disk** e seleziona la cartella root `Rehab_TrA.I.ner`.
2. Apri la scena [`Assets/Scenes/Scene_Welcome.unity`](../Assets/Scenes/Scene_Welcome.unity) *(oppure direttamente [`Assets/Scenes/SceneAR_UI.unity`](../Assets/Scenes/SceneAR_UI.unity))*.
3. Nella finestra **Game**, passa alla vista **Simulator** in orientamento verticale (**Portrait**) e premi **Play**:
   - con una webcam collegata si attiva automaticamente il tracking AI reale;
   - senza webcam il sistema utilizza il fallback `MockPoseProvider` (o una clip video di test).

Per tutti i dettagli architetturali e implementativi consulta [`Documentazione_Tecnica.md`](./Documentazione_Tecnica.md).
