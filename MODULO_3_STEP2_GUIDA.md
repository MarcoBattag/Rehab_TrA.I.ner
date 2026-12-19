# Guida Completa — Modulo 3, Step 2 (`PoseMathUtils` & `JitterTracker`)

File di riferimento nel progetto:
- `Assets/Scripts/Math/PoseMathUtils.cs`
- `Assets/Scripts/Math/JitterTracker.cs`

---

## 1. Obiettivo dello Step 2

Lo Step 2 costruisce tutto il **motore matematico 3D** del Modulo 3.  
Entrambe le classi sono **C# puro** (non ereditano da `MonoBehaviour`): non vanno attaccate a nessun GameObject nella scena, ma verranno chiamate dallo Step 4 (`ExerciseEvaluator.cs`). Questo le rende pulite, veloci e riutilizzabili su qualsiasi esercizio (`AirSquat`, `PushUp`, `Plank`, `Situps`, ecc.) e su qualsiasi avatar Humanoid (`Y Bot` o `X Bot`).

### Dipendenze / `using`
- `UnityEngine` (`Vector3`, `Mathf`)
- `System.Collections.Generic` (`Queue<T>`, `Dictionary<TKey, TValue>` in `JitterTracker`)
- `RehabTrainer.Core` (`PoseFrame`, `PoseLandmark`)

---

## 2. Come funziona `PoseMathUtils.cs`

È una classe `static` che contiene le formule geometriche principali.

### 2.1 Angolo Articolare 3D — `CalculateAngle(Vector3 a, Vector3 b, Vector3 c)`
Dato un giunto centrale **`B`** (es. Ginocchio) e i due giunti adiacenti **`A`** (Anca) e **`C`** (Caviglia):
1. Si costruiscono i due vettori uscenti dal vertice `B`:
   - $\vec{u} = A - B$
   - $\vec{v} = C - B$
2. `Vector3.Angle(u, v)` calcola l'angolo interno $\theta \in [0^\circ, 180^\circ]$ usando il **prodotto scalare** (*dot product*):
   $$\theta = \arccos\!\left(\frac{\vec{u} \cdot \vec{v}}{\|\vec{u}\|\,\|\vec{v}\|}\right)$$
3. **Valori pratici (Squat)**:
   - Gambe distese in piedi → `~170°–180°`
   - Accosciata parallela → `~85°–100°`
4. **Sicurezza**: se uno dei due vettori è quasi nullo (`sqrMagnitude < 1e-8f`), restituisce `0f` evitando divisioni per zero / `NaN`.

### 2.2 Angolo Proiettato su un Piano — `CalculateProjectedAngle(a, b, c, planeNormal)`
Usa `Vector3.ProjectOnPlane(v, planeNormal)` per "schiacciare" i due vettori su un piano specifico prima di misurarne l'angolo:
- **Piano sagittale (vista di lato)**: isola flessione/estensione di ginocchio e anca ignorando oscillazioni laterali.
- **Piano frontale (vista da davanti)**: utile per rilevare il valgismo del ginocchio (ginocchia che cedono verso l'interno).

### 2.3 Controllo di Visibilità — `TryCalculateJointAngle(...)`
BlazePose assegna a ogni punto un punteggio `visibility` tra `0` e `1`.  
Prima di calcolare un angolo, `TryCalculateJointAngle` verifica che tutti e 3 i punti (`A`, `B`, `C`) abbiano `visibility >= 0.5f`. Se un punto è coperto o fuori inquadratura, il metodo restituisce `false` così non sporca le metriche con angoli inventati.

### 2.4 Centramento sul Bacino (Hip-Centered Normalization) — `TryGetMidHip` & `ComputeHipCenteredDeviationMm`
**Problema**: l'utente reale nella stanza e l'avatar fantasma in AR possono trovarsi a 30–50 cm di distanza tra loro. Se misurassi `Vector3.Distance(userKnee, ghostKnee)` direttamente in coordinate World, l'errore risulterebbe enorme anche con una postura perfetta!

**Soluzione**:
1. Si calcola il centro del bacino (`MidHip`) di entrambi:
   $$\text{MidHip} = \frac{\text{LeftHip} + \text{RightHip}}{2}$$
2. Per ogni giunto monitorato (spalle, gomiti, polsi, anche, ginocchia, caviglie), si trasforma la posizione in **coordinate relative al bacino**:
   - `userRel = userJoint - userMidHip`
   - `ghostRel = ghostJoint - ghostMidHip`
3. Si calcola il vettore errore dal giunto dell'utente verso quello ideale del fantasma:
   - `delta = ghostRel - userRel`
   - Distanza in **millimetri**: `distMm = delta.magnitude * 1000f` *(in Unity 1 unità = 1 metro = 1000 mm)*.
4. Si fa la **media** su tutti i giunti validi → **`meanDeviationMm`**.
5. Si salva il giunto con la deviazione massima:
   - `worstJoint` → quale articolazione è più fuori posto (per colorare di rosso il Ghost Shader).
   - `worstCorrectionDir = delta.normalized` → direzione 3D normalizzata della **freccia correttiva** verso la postura ideale!

### 2.5 Punteggio di Sincronizzazione (%) — `ComputeMatchPercent(...)`
Converte errore angolare (`meanAngleErrorDeg`) e deviazione spaziale (`meanDeviationMm`) in un punteggio leggibile **`0–100%`**:
1. Normalizza l'errore angolare tra `0` e `1` rispetto a una soglia massima (es. `maxAngleErrorDeg = 45°`):
   $$\text{angleScore} = 1 - \text{Clamp01}\!\left(\frac{\text{meanAngleErrorDeg}}{45^\circ}\right)$$
2. Se l'avatar fantasma è attivo, normalizza anche la deviazione spaziale (es. `maxDeviationMm = 200 mm`):
   $$\text{spatialScore} = 1 - \text{Clamp01}\!\left(\frac{\text{meanDeviationMm}}{200\text{ mm}}\right)$$
3. Combina i due punteggi con media pesata (**60% angoli biomeccanici + 40% sovrapposizione 3D col fantasma**):
   $$\text{matchPercent} = (0.6 \cdot \text{angleScore} + 0.4 \cdot \text{spatialScore}) \times 100$$
   - Gli angoli pesano di più perché sono indipendenti dall'altezza/corporatura dell'utente (e funzionano identici sia con `Y Bot` che con `X Bot`).

---

## 3. Come funziona `JitterTracker.cs`

### 3.1 A cosa serve (*"Show It with Numbers"*)
Quando una rete neurale come BlazePose gira in tempo reale su webcam/smartphone, i punti 3D oscillano leggermente anche quando la persona è immobile (**jittering spaziale**).  
`JitterTracker` quantifica questa instabilità in **millimetri (`spatialJitterMm`)**, utile in sede d'esame per:
- Dimostrare la stabilità del tracking a utente fermo.
- Confrontare numericamente il jitter **prima e dopo** un filtro di smoothing.

### 3.2 Strutture Dati Usate
- **`Dictionary<PoseLandmark, Queue<Vector3>>`**: associa a ciascuno dei 12 giunti principali una **coda FIFO** (`Queue<Vector3>`) di lunghezza fissa `windowSize = 30` frame (~0.5–1 secondo di storia).
- A ogni frame si fa `Enqueue(nuovaPosizione)` e, se `Count > 30`, `Dequeue()` scarta il campione più vecchio (**finestra scorrevole**).

### 3.3 Formula Matematica (Deviazione Standard 3D / RMS)
Per ogni giunto con almeno 2 campioni nella coda:
1. Calcola il **baricentro (media 3D)** della finestra:
   $$\bar{p} = \frac{1}{N} \sum_{i=1}^{N} p_i$$
2. Calcola la distanza quadratica media dal baricentro e ne fa la radice (**RMS / deviazione standard 3D**), convertita in **mm**:
   $$\sigma_{\text{mm}} = \sqrt{\frac{1}{N} \sum_{i=1}^{N} \|p_i - \bar{p}\|^2} \times 1000$$
3. Fa la media di $\sigma_{\text{mm}}$ su tutti i giunti visibili → **`CurrentJitterMm`**.

> **Dettaglio di performance**: nel ciclo sommiamo `(pos - mean).sqrMagnitude` invece di `.magnitude`, così eseguiamo **una sola radice quadrata (`Mathf.Sqrt`)** alla fine invece di 30 radici quadrate per giunto a ogni frame.

---

## 4. Documentazione Ufficiale

### Unity Scripting API
- **`Vector3.Angle`**: https://docs.unity3d.com/ScriptReference/Vector3.Angle.html
- **`Vector3.Dot` (prodotto scalare)**: https://docs.unity3d.com/ScriptReference/Vector3.Dot.html
- **`Vector3.ProjectOnPlane`**: https://docs.unity3d.com/ScriptReference/Vector3.ProjectOnPlane.html
- **`Vector3.sqrMagnitude` (ottimizzazione distanze)**: https://docs.unity3d.com/ScriptReference/Vector3-sqrMagnitude.html
- **`Mathf.Clamp01`**: https://docs.unity3d.com/ScriptReference/Mathf.Clamp01.html

### Microsoft C# / .NET
- **`Queue<T>` (coda FIFO per finestra scorrevole)**: https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.queue-1
- **`Dictionary<TKey, TValue>`**: https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.dictionary-2

### Computer Vision / BlazePose
- **Google MediaPipe Pose Landmarker (33 keypoints & world coordinates)**: https://ai.google.dev/edge/mediapipe/solutions/vision/pose_landmarker

---

## 5. Video Tutorial Consigliati

- **Matematica Vettoriale per Game Dev (Dot Product, Angoli, Proiezioni)** — *Freya Holmér — Math for Game Devs*:  
  https://www.youtube.com/results?search_query=Freya+Holmer+Math+for+Game+Devs+vectors+dot+product
- **Vector3.Angle e Vector Math in Unity C#**:  
  https://www.youtube.com/results?search_query=Unity+Vector3+Angle+Dot+Product+tutorial
- **Calcolo angoli articolari su MediaPipe (Anca–Ginocchio–Caviglia)** — *Nicholas Renotte*:  
  https://www.youtube.com/results?search_query=Nicholas+Renotte+AI+Pose+Estimation+MediaPipe+Gym+Tracker
- **Queue e Dictionary in C# per Unity** — *Code Monkey / Brackeys*:  
  https://www.youtube.com/results?search_query=Unity+C%23+Queue+Dictionary+tutorial
- **Deviazione Standard e RMS (spiegazione visiva rapida per capire `JitterTracker`)**:  
  https://www.youtube.com/results?search_query=Standard+Deviation+RMS+error+explained+visually
