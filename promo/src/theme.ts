/**
 * The video's palette and type, in one place.
 *
 * Two accents, and they mean something rather than decorate: amber is the status quo the
 * video is complaining about, blue is Monitorly. Nothing warm appears after the turn, and
 * nothing blue appears before it, so the colour carries the argument even with the sound off
 * — which is how a README video is watched about half the time.
 *
 * The blue is the app's own, lifted from the icon so the video and the thing it is selling
 * are visibly the same product.
 */
export const C = {
  bg: '#0B0E14',
  bgLift: '#11151D',
  surface: '#161B24',
  surfaceEdge: '#232A36',

  ink: '#EEF2F7',
  inkDim: '#8C97A8',
  inkFaint: '#4E5766',

  accent: '#56A2FA',
  accentDeep: '#2E6FD1',
  accentGlow: 'rgba(86, 162, 250, 0.28)',

  warm: '#F5A524',
  warmDeep: '#C97B10',
  warmGlow: 'rgba(245, 165, 36, 0.22)',
} as const;

/**
 * Segoe UI Variable Display is the Windows 11 display face — the same family the app's own
 * chrome uses. The video is rendered once and committed as an MP4, so relying on a local
 * font is safe here in a way it would not be for a web page.
 */
export const F = {
  display: '"Segoe UI Variable Display", "Segoe UI", system-ui, sans-serif',
  text: '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif',
  mono: '"Cascadia Mono", "Consolas", ui-monospace, monospace',
} as const;

export const FPS = 30;
export const W = 1920;
export const H = 1080;
