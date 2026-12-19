# Guida Completa — Modulo 3, Step 3 (`RepCounterFSM`)

File previsto nel progetto:
- `Assets/Scripts/Math/RepCounterFSM.cs`

---

## 1. A cosa serve lo Step 3

Lo Step 3 implementa il **contatore automatico delle ripetizioni** tramite una **Finite State Machine (FSM — Macchina a Stati Finiti)**.  
Come da specifica del progetto **Rehab TrA.I.ner**, il contatore non deve limitarsi a contare ogni movimento: deve **incrementare `repCount` solo quando la ripetizione è eseguita correttamente (matching posturale medio ≥ 75%)**.

### Dipendenze / `using`
- Solo `UnityEngine` (`Mathf`) — è una classe C# pura, indipendente da `MonoBehaviour`, riutilizzabile per qualsiasi esercizio e qualsiasi avatar (`Y Bot` o `X Bot`).

---

## 2. Perché NON basta un semplice `if`

Immagina di scrivere:
```csharp
if (kneeAngle < 105f) repCount++;
```
Questo approccio fallisce subito per **3 motivi**:
1. **Ripetizioni multiple sullo stesso squat**: a 60 FPS, restando in basso per 1 secondo, l'`if` verrebbe eseguito 60 volte → 60 reps al posto di 1.
2. **Rumore / Jitter sulla soglia**: se l'angolo oscilla `104° → 106° → 104°` per il tremolio dell'AI, anche con un flag booleano verrebbero contate ripetizioni fantasma.
3. **Nessuna verifica dell'esecuzione completa**: non distingue una mezza discesa da una ripetizione completa (discesa + punto basso + risalita) e non può calcolare la qualità media dell'intera ripetizione.

---

## 3. Come funziona la FSM con Isteresi

### 3.1 Doppia Soglia (Isteresi)
Invece di una sola soglia, si usano **due soglie separate da una fascia cuscinetto (isteresi)**, ad esempio per l'**Air Squat** (angolo `Anca–Ginocchio–Caviglia`):
- **`StartThresholdDeg = 155°`**: l'utente è nella posizione di partenza (in piedi).
- **`PeakThresholdDeg = 105°`**: l'utente ha raggiunto il picco del movimento (profondità corretta dello squat).
- La fascia tra `105°` e `155°` assorbe il rumore: anche se l'angolo oscilla di `±5°`, non genera mai falsi conteggi.

### 3.2 Diagramma degli Stati (Esercizi Ciclici)

```mermaid
stateDiagram-v2
    [*] --> Start
    Start --> MovingToPeak : supera StartThreshold (inizia accumulo match%)
    MovingToPeak --> Peak : raggiunge PeakThreshold (picco raggiunto)
    MovingToPeak --> Start : torna a StartThreshold (movimento interrotto, non conta)
    Peak --> ReturningToStart : lascia PeakThreshold (inizia ritorno)
    ReturningToStart --> Start : torna a StartThreshold (valuta media match% >= 75%)
    ReturningToStart --> Peak : rientra in PeakThreshold
```

### 3.3 Validazione Qualitativa (Soglia ≥ 75%)
Durante tutte le fasi attive della ripetizione (`MovingToPeak`, `Peak`, `ReturningToStart`):
- A ogni frame accumuliamo:
  - `repMatchSum += currentMatchPercent`
  - `repMatchSamples++`
- Quando lo stato passa da `ReturningToStart` → `Start` (ripetizione conclusa), calcoliamo la media sull'intero arco del movimento:
  $$\text{LastRepAverageMatch} = \frac{\text{repMatchSum}}{\text{repMatchSamples}}$$
  - Se **`>= 75%`**: `RepCount++`, `LastRepWasValid = true`, `RepJustCompleted = true`.
  - Se **`< 75%`**: `RepCount` **non** cambia, `LastRepWasValid = false`, `RepJustRejected = true` *(utile alla UI per mostrare un avviso tipo "Ripetizione non valida: postura < 75%")*.
- Infine azzeriamo l'accumulatore per la ripetizione successiva.

### 3.4 Due estensioni utili già previste nella classe
1. **`IsHoldExercise` (per esercizi isometrici come il Plank)**:
   - Nel Plank non c'è un ciclo Start/Peak: lo stato resta `Holding`.
   - Accumula `HoldSeconds += deltaTime` finché `currentMatchPercent >= 75%` e aggiorna `RepCount` a ogni secondo valido completato.
2. **`InvertDirection`**:
   - Normalmente (Squat, Push Up, Situps) l'angolo **diminuisce** andando da `Start` a `Peak` (es. `170° → 90°`).
   - Se un esercizio parte chiuso e si **apre** verso il `Peak` (es. `KettlebellSwing` sull'anca o aperture laterali), basta impostare `InvertDirection = true` e la stessa FSM funziona al contrario senza duplicare codice.

---

## 4. Soglie Indicative per gli Esercizi del Progetto

| Esercizio | Articolazione Primaria | `StartThresholdDeg` | `PeakThresholdDeg` | Tipo |
| :--- | :--- | :---: | :---: | :--- |
| **Air Squat** | `LeftHip – LeftKnee – LeftAnkle` | `155°` | `105°` | Ciclico |
| **Push Up** | `LeftShoulder – LeftElbow – LeftWrist` | `155°` | `95°` | Ciclico |
| **Situps** | `LeftShoulder – LeftHip – LeftKnee` | `135°` | `70°` | Ciclico |
| **Plank** | `LeftShoulder – LeftHip – LeftAnkle` | — | — | Isometrico (`Holding`) |
| **Kettlebell Swing** | `LeftShoulder – LeftHip – LeftKnee` | `125°` | `165°` | Ciclico (`InvertDirection = true`) |
| **Snatch** | `LeftHip – LeftKnee – LeftAnkle` | `155°` | `105°` | Ciclico |

*(Tutti questi valori saranno poi facilmente tarabili da Inspector nello Step 4 tramite `ExerciseConfig`!)*

---

## 5. Interfaccia della Classe `RepCounterFSM.cs`

- **Enum**: `RepState { Start, MovingToPeak, Peak, ReturningToStart, Holding }`
- **Metodi principali**:
  - `Configure(startThresholdDeg, peakThresholdDeg, minValidMatchPercent, isHoldExercise, invertDirection)` → imposta i parametri dell'esercizio e azzera lo stato.
  - `Update(float primaryAngleDeg, float currentMatchPercent, float deltaTime)` → fa avanzare la FSM di 1 frame.
  - `Reset()` → riporta contatore e stato all'inizio (es. quando cambi esercizio o perdi il tracking).
- **Proprietà di lettura** (per `ExerciseEvaluator` e UI):
  - `CurrentState`, `RepCount`, `HoldSeconds`
  - `CurrentRepAverageMatch`, `LastRepAverageMatch`, `LastRepWasValid`
  - `RepJustCompleted`, `RepJustRejected`

---

## 6. Documentazione Ufficiale

### C# / .NET
- **`enum` in C# (stati della FSM)**: https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/enum
- **`switch` statement in C#**: https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/selection-statements#the-switch-statement

### Unity Scripting API
- **`Time.deltaTime` (per il timer isometrico del Plank)**: https://docs.unity3d.com/ScriptReference/Time-deltaTime.html
- **`Mathf.Clamp` e `Mathf.FloorToInt`**: https://docs.unity3d.com/ScriptReference/Mathf.Clamp.html

### Concetto di Isteresi & FSM
- **Finite State Machine (Pattern di programmazione nei giochi — *Game Programming Patterns*, capitolo gratuito online)**: https://gameprogrammingpatterns.com/state.html

---

## 7. Video Tutorial Consigliati

- **Finite State Machine (FSM) in Unity C# (spiegazione chiara con `enum` + `switch`)**:  
  https://www.youtube.com/results?search_query=Unity+Finite+State+Machine+enum+switch+tutorial
- **AI Squat / Rep Counter con stati Up/Down su MediaPipe** — *Nicholas Renotte*:  
  https://www.youtube.com/results?search_query=Nicholas+Renotte+AI+Pose+Estimation+MediaPipe+Gym+Tracker
- **Cos'è l'Isteresi (Hysteresis) per evitare falsi trigger da rumore**:  
  https://www.youtube.com/results?search_query=hysteresis+threshold+explained+simply
