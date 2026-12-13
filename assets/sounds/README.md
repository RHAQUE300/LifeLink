# LifeLink Sonic Identity

Version 1.0 · Original composition for LifeLink

## Signature motif

The permanent four-note LifeLink signature is **D5 – F♯5 – A5 – E6**. Its contour rises through a D-major triad and opens to the ninth, giving it a warm, luminous, gently forward-looking character. The motif uses a soft bell-like sine partial structure with a rounded lower component and restrained upper shimmer. No sampled, stock, or third-party recordings are used.

- Concert pitch: D major colour; four notes.
- Reference sample format: WAV, PCM signed 16-bit, 44.1 kHz, mono.
- Master: `motif-master.wav`.
- Startup presents the full motif; shutdown turns it around and resolves downward.
- Short interaction cues use fragments, inversions or rhythmically reduced forms of the same pitch family.

## Library

| Asset | Intended use |
|---|---|
| `motif-master.wav` | Signature reference |
| `startup.wav`, `shutdown.wav` | Application lifecycle |
| `app-launch.wav`, `app-close.wav`, `app-switch.wav` | App lifecycle and switching |
| `select.wav`, `dropdown-open.wav`, `dropdown-close.wav` | Interface interaction |
| `toggle-on.wav`, `toggle-off.wav` | State changes |
| `success.wav`, `error.wav`, `warning.wav` | Operation feedback |
| `notification.wav` | Notifications |
| `task-complete.wav` | Background task completion |

## Playback conventions

- Frequent UI cues are short and quiet; they must not compete with speech or media.
- One master gain applies the user's volume preference. Category switches independently mute lifecycle, interaction, app, feedback and notification cues.
- Playback is rate-limited and deduplicated. New cues replace lower-priority cues in the same channel; critical alerts may pre-empt ordinary cues.
- WAV assets are independent of UI animation. Keep the master recording and this convention document with product source.
- Future redesigns reuse these assets or deliberately version a compatible successor, never unrelated stock effects.

## Mastering and editing

The WAVs are original additive synthesis renders at the common sample specification above. Preserve the four-note interval contour, rounded bell timbre and relative loudness hierarchy in future variants. Keep the master WAV unchanged; edit variants rather than overwriting it.
