# The explainer videos

Two cuts of the same film -- fifteen seconds and thirty -- on the project README. Built with [Remotion](https://remotion.dev) —
React that renders to frames — and cut to a voiceover generated with ElevenLabs.

The finished files are committed at [`../assets/monitorly-15s.mp4`](../assets/monitorly-15s.mp4) and [`../assets/monitorly-30s.mp4`](../assets/monitorly-30s.mp4).
Nothing here needs to be run to use Monitorly; this is only how the video is rebuilt.

## Why it is built rather than edited

The video is cut to the narration, not the other way round. `script.json` holds every line;
`Build-Audio.ps1` turns each into its own MP3 and measures how long it actually is; the
composition gives each scene exactly that long plus a hold chosen per beat. Re-word a line
and the cut follows it, with no timeline to nudge by hand.

The two cuts are not a long version and a trim of it. Fifteen seconds buys about thirty-five
words — one problem, one answer, one proof, the name — and there is no room in that for why
the obvious fix fails. The thirty has room for it, so it says it. Same scenes, different
argument.

That is also why each line is a separate file rather than one long take — a single take
would have to be re-recorded whole and re-synced whenever one sentence changed.

## Rebuilding it

The API key is never stored in this repo. Pass it through the environment:

```powershell
$env:ELEVENLABS_API_KEY = '...'          # from elevenlabs.io, needs only text_to_speech
.\promo\tools\Build-Audio.ps1            # narration, music and effects; only re-requests what changed
cd promo
npm install
npm run render                           # both cuts into out/
```

Then copy the two files in `out/` over their counterparts in `../assets/`.

**To make the video play inline on the README**, GitHub needs a user-content URL: drag
`assets/monitorly-15s.mp4` into any GitHub issue comment, copy the
`https://github.com/user-attachments/...` URL it produces, and put that bare URL on its own
line where the poster image is. Do not submit the comment. A repo-relative path renders as a
download link however it is marked up, which is why the README links a poster instead.

`npm run studio` opens Remotion's editor, which is the fast way to work on a scene — it
scrubs, so a timing problem is visible immediately rather than one render later.

## What is where

| | |
|---|---|
| `script.json` | Both cuts, the voice, the music prompt and the effect prompts |
| `public/vo/<cut>/` | Narration per cut, and a manifest of the measured durations |
| `public/audio/` | The music bed for each cut, and the four sound effects |
| `public/shots/` | Real captures of the running app — the band, the settings window, the icon |
| `src/theme.ts` | Palette and type. Amber is the status quo, blue is Monitorly; nothing warm appears after the turn |
| `src/parts.tsx` | Monitors, windows, captions, the generic desk gadget |
| `src/scenes.tsx` | The beats, one component each. Both cuts draw from the same set |
| `src/Root.tsx` | Both compositions, the timing table, and where each effect fires |

## Two things that will bite

**Hooks in loops.** Several scenes animate a list. Use the pure `ease(frame, delay, over)`
rather than the `useIn` hook inside a `.map` or a conditional — a hook whose call count
changes between frames fails the render, which is how the first attempt died.

**Fonts are local.** The video is set in Segoe UI Variable, which is present on Windows and
not embedded. Rendering on another platform will silently substitute. That is acceptable
because the video is rendered once and the MP4 is what ships.
