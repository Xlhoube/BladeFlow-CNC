export type KeyboardJogTier = 'slow' | 'normal' | 'fast';

export interface KeyboardJogCommand {
  axis: 'X' | 'Y' | 'Z';
  deltaMm: number;
  speedMmPerSec: number;
  tier: KeyboardJogTier;
}

const XY_TIER_PRESETS: Record<KeyboardJogTier, { step: number; speed: number }> = {
  slow: { step: 1, speed: 15 },
  normal: { step: 10, speed: 60 },
  fast: { step: 50, speed: 200 },
};

const Z_TIER_PRESETS: Record<KeyboardJogTier, { step: number; speed: number }> = {
  slow: { step: 0.1, speed: 5 },
  normal: { step: 1, speed: 15 },
  fast: { step: 5, speed: 35 },
};

export function resolveKeyboardJog(
  key: string,
  shiftKey: boolean,
  ctrlKey: boolean,
  originPosition?: string
): KeyboardJogCommand | null {
  const tier: KeyboardJogTier = ctrlKey ? 'slow' : shiftKey ? 'fast' : 'normal';
  const xy = XY_TIER_PRESETS[tier];
  const z = Z_TIER_PRESETS[tier];

  const orig = (originPosition || 'RightBottom').toLowerCase();
  const isRight = orig.includes('right');
  const isTop = orig.includes('top');

  switch (key) {
    case 'ArrowRight':
      return { axis: 'X', deltaMm: isRight ? -xy.step : xy.step, speedMmPerSec: xy.speed, tier };
    case 'ArrowLeft':
      return { axis: 'X', deltaMm: isRight ? xy.step : -xy.step, speedMmPerSec: xy.speed, tier };
    case 'ArrowUp':
      return { axis: 'Y', deltaMm: isTop ? -xy.step : xy.step, speedMmPerSec: xy.speed, tier };
    case 'ArrowDown':
      return { axis: 'Y', deltaMm: isTop ? xy.step : -xy.step, speedMmPerSec: xy.speed, tier };
    case 'PageUp':
      return { axis: 'Z', deltaMm: z.step, speedMmPerSec: z.speed, tier };
    case 'PageDown':
      return { axis: 'Z', deltaMm: -z.step, speedMmPerSec: z.speed, tier };
    default:
      return null;
  }
}
