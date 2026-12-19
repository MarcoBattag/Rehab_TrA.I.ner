# Guida Sviluppo — Modulo 3 (3D Math, Valutazione Postura & Metriche)

Progetto: **Rehab TrA.I.ner** (Unity 6)  
Branch di lavoro: `Mod3`  
Cartella script: `Assets/Scripts/Math/`  
Scena di test isolata: `Assets/Scenes/Test_Math.unity`

---

## 1. Ruolo del Modulo 3 nella Pipeline

```text
[Modulo 1-2: Camera + AI] ──(PoseFrame)──▶ [Modulo 3: 3D Math] ──(ExerciseFeedback)──▶ [Modulo 4: AR / Ghost / UI]
```

- **Input**: `PoseFrame` (`Assets/Scripts/Core/PoseFrame.cs`) — 33 keypoints 3D BlazePose dell'utente + `PoseFrame` dell'avatar fantasma.
- **Output**: `ExerciseFeedback` (`Assets/Scripts/Core/ExerciseFeedback.cs`) — `repCount`, `matchPercent`, `meanDeviationMm`, `meanAngleErrorDeg`, `spatialJitterMm`, `hasError`, `errorJoint`, `errorWorldPos`, `correctionDir`, `message`.

### Librerie / `using` necessari
Non serve scaricare nessun pacchetto esterno: è tutto **C# + UnityEngine**.

```csharp
using System;               // Action<PoseFrame>, eventi C# (non necessario in AnimatorPoseExtractor)
using UnityEngine;          // Animator, HumanBodyBones, Vector3, Gizmos, Random, Time
using RehabTrainer.Core;    // PoseFrame, PoseLandmark, ExerciseFeedback, ExerciseType
```

---

## 2. Roadmap Operativa (Ordine Consigliato)

### Step 1 — Estrattore Ossa & Mock dell'Utente (`AnimatorPoseExtractor.cs` + `MockPoseProvider.cs`)
Permette di sviluppare e testare tutto il Modulo 3 **senza dipendere dai Moduli 1, 2 e 4**.

- **`AnimatorPoseExtractor.cs`** (`static class`): legge le ossa `HumanBodyBones` di un `Animator` Humanoid (`Y Bot`) tramite `animator.GetBoneTransform(...)` e riempie un `PoseFrame`. *(Verrà riusata anche nel prodotto finale per leggere la posa dell'avatar fantasma.)*
- **`MockPoseProvider.cs`** (`MonoBehaviour`): usa `AnimatorPoseExtractor` in `LateUpdate()` sull'avatar di test e aggiunge due slider in Inspector:
  - `simulatedKneeOffsetZ` (`-0.4f..0.4f` m) → simula un errore posturale sul ginocchio.
  - `simulatedNoiseMm` (`0f..30f` mm) → simula il rumore/jitter dell'AI (`Random.insideUnitSphere * (simulatedNoiseMm * 0.001f)`).
  - Espone `public event Action<PoseFrame> OnPoseUpdated;` e disegna i punti con `OnDrawGizmos()`.

#### Tabella Mapping `PoseLandmark` (BlazePose) ↔ `HumanBodyBones` (Unity)
> **Nota importante**: in Unity l'articolazione della spalla è `LeftUpperArm` / `RightUpperArm` (non `LeftShoulder`, che è la clavicola).

| PoseLandmark (BlazePose) | Indice | HumanBodyBones (Unity) |
| :--- | :---: | :--- |
| `Nose` | 0 | `Head` |
| `LeftShoulder` / `RightShoulder` | 11 / 12 | `LeftUpperArm` / `RightUpperArm` |
| `LeftElbow` / `RightElbow` | 13 / 14 | `LeftLowerArm` / `RightLowerArm` |
| `LeftWrist` / `RightWrist` | 15 / 16 | `LeftHand` / `RightHand` |
| `LeftHip` / `RightHip` | 23 / 24 | `LeftUpperLeg` / `RightUpperLeg` |
| `LeftKnee` / `RightKnee` | 25 / 26 | `LeftLowerLeg` / `RightLowerLeg` |
| `LeftAnkle` / `RightAnkle` | 27 / 28 | `LeftFoot` / `RightFoot` |
| `LeftFootIndex` / `RightFootIndex` | 31 / 32 | `LeftToes` / `RightToes` |

---

### Step 2 — Matematica 3D & Metriche Quantitative (`PoseMathUtils.cs` + `JitterTracker.cs`)
- **Angolo articolare (°)**: `Vector3.Angle(A - B, C - B)` (es. `A = Anca`, `B = Ginocchio`, `C = Caviglia`).
- **Proiezione su piano**: `Vector3.ProjectOnPlane(...)` per isolare piano sagittale/frontale.
- **Vettore di correzione 3D**: `(ghostJointPos - userJointPos).normalized` → `correctionDir`.
- **Deviazione media (`meanDeviationMm`)**: allineamento sul centro del bacino (`MidHip`), poi distanza euclidea media tra giunti utente e fantasma `* 1000f`.
- **Errore angolare medio (`meanAngleErrorDeg`)**: differenza media in gradi tra gli angoli dell'utente e quelli di riferimento.
- **Score di sincronizzazione (`matchPercent`)**: conversione dell'errore in percentuale `0–100%`.
- **Jittering spaziale (`spatialJitterMm`)**: deviazione standard 3D su una finestra scorrevole di ~30 frame (`Queue<Vector3>`) a utente fermo.

---

### Step 3 — Contatore Ripetizioni con Macchina a Stati (`RepCounterFSM.cs`)
- Stati tipici (es. **Air Squat**): `Standing → Descending → Bottom → Ascending → RepCounted`.
- **Isteresi (doppia soglia)** per evitare falsi conteggi da rumore:
  - Entra in `Bottom` sotto `~100°`.
  - Completa la ripetizione solo risalendo sopra `~155°`.
- **Soglia qualitativa (da specifica)**: incrementa `repCount` solo se il `matchPercent` medio durante la ripetizione è **≥ 75%**.

#### Range of Motion (ROM) indicativi per gli esercizi
- **Air Squat**: ginocchio in piedi `~165°–180°`, in accosciata `~80°–100°`; controllo ginocchio oltre punta del piede (`Knee` vs `FootIndex`) e inclinazione schiena (`Shoulder–Hip` vs `Vector3.up`).
- **Push Up**: gomito esteso `~160°–175°`, piegato `~75°–95°`; allineamento `Shoulder–Hip–Ankle ~170°–180°`.
- **Plank**: allineamento `Shoulder–Hip–Ankle` vicino a `180°` (tolleranza `±15°`).

---

### Step 4 — Valutatore & Configurazione Esercizi (`ExerciseEvaluator.cs` + `ExerciseConfig.cs`)
- `ExerciseConfig` (`ScriptableObject`): memorizza per ogni esercizio giunti chiave, soglie angolari, tolleranze e messaggi di errore modificabili da Inspector.
- `ExerciseEvaluator` (`MonoBehaviour`): riceve `PoseFrame` utente e fantasma, chiama `PoseMathUtils` e `RepCounterFSM`, compila `ExerciseFeedback` e lo pubblica tramite evento `OnFeedbackUpdated`.

---

### Step 5 — Test & Push su `Mod3`
- Verifica in `Test_Math.unity`:
  1. Squat corretto → `matchPercent` alto, `repCount` incrementa.
  2. Errore simulato (`simulatedKneeOffsetZ`) → `hasError = true`, `errorJoint = LeftKnee`, `meanDeviationMm` e `meanAngleErrorDeg` in aumento, rep non contata se `< 75%`.
  3. Utente fermo con `simulatedNoiseMm` → verifica valore di `spatialJitterMm`.
- Commit e push sul branch `Mod3`.

---

## 3. Documentazione Ufficiale

- **Unity `Animator.GetBoneTransform`**: https://docs.unity3d.com/ScriptReference/Animator.GetBoneTransform.html
- **Unity `HumanBodyBones` (elenco completo ossa)**: https://docs.unity3d.com/ScriptReference/HumanBodyBones.html
- **Unity `MonoBehaviour.OnDrawGizmos`**: https://docs.unity3d.com/ScriptReference/MonoBehaviour.OnDrawGizmos.html
- **Unity `Vector3.Angle`**: https://docs.unity3d.com/ScriptReference/Vector3.Angle.html
- **Google MediaPipe Pose Landmarker (mappa ufficiale 33 keypoints)**: https://ai.google.dev/edge/mediapipe/solutions/vision/pose_landmarker

---

## 4. Video Tutorial & Codice di Riferimento

- **Nicholas Renotte — AI Pose Estimation & AI Gym Tracker (calcolo angoli + contatore reps)**:  
  https://www.youtube.com/results?search_query=Nicholas+Renotte+AI+Pose+Estimation+MediaPipe+Gym+Tracker
- **Repository GitHub di riferimento (Nicholas Renotte)**:  
  https://github.com/nicknochnack/MediaPipePoseEstimation
- **Murtaza's Workshop — 3D Pose Estimation in Unity con MediaPipe**:  
  https://www.youtube.com/results?search_query=Murtaza+Workshop+3D+Pose+Estimation+Unity+MediaPipe
- **Unity `Animator.GetBoneTransform` & `HumanBodyBones`**:  
  https://www.youtube.com/results?search_query=Unity+Animator+GetBoneTransform+HumanBodyBones
- **Unity `OnDrawGizmos` (debug visivo 3D in Scene View)**:  
  https://www.youtube.com/results?search_query=Unity+OnDrawGizmos+tutorial+Code+Monkey
