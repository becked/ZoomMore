# Event Lottery Weight System

How Old World's event system selects which events fire using a two-stage weighted lottery.

## Overview

The event system uses a **two-stage weighted lottery**. Events pass through multiple filters before weighted random selection.

## Complete Flow

```
Trigger Fires
    │
    ▼
Trigger iProb check (may abort)
    │
    ▼
For each event registered to trigger:
    ├─ canDoEventStory() check
    ├─ Event iProb check (random %)
    ├─ MortalitySkipProb check
    ├─ Class validation
    ├─ Full prereq validation
    └─ Subject finding
    │
    ▼
Events with subjects → Calculate weights
    │
    ▼
Priority filtering (highest priority only)
    │
    ▼
+1 boost for new events
    │
    ▼
randomDieMap() weighted lottery
    │
    ▼
Selected event fires
```

## Weight Formula

```
Final Weight = max(1, BaseWeight + Σ(LeaderRating × RatingWeight))
```

## Key XML Fields

| Field | Type | Description |
|-------|------|-------------|
| `iWeight` | int | Base weight for lottery (1-20, 0 disables) |
| `iProb` | int | Probability event enters pool (1-100, 0 = always) |
| `iPriority` | int | Higher priority blocks lower priority events |
| `iMinTurns` | int | Earliest turn event can fire |
| `iMaxTurns` | int | Latest turn event can fire |
| `iRepeatTurns` | int | Turns between firings (-1 = once ever) |
| `bMultiples` | bool | Bypasses lottery (always fires if valid) |

## Source Files

- `Reference/XML/Infos/eventStory.xml` - Event definitions
- `Reference/XML/Infos/eventTrigger.xml` - Trigger definitions
- `Reference/Source/Base/Game/GameCore/PlayerEvent.cs` - Core event system
- `Reference/Source/Base/Game/GameCore/Utils.cs` - Lottery function
