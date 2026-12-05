import { DUNGEONS } from '../data/dungeonsData';
import { NEW_ISLANDS } from '../data/worldIslands';
import type {
  AudioBusVolumes,
  AudioPrefs,
  GameEvent,
  GameState,
  GraphicsQualityPreset,
  IslandId,
  ScreenMode,
  SpeakerPortraitId,
  WildlifeDensity,
  ZoneId,
} from '../game/types';
import { DragonPortraitFacialController } from './modalsController';

export type PauseAudioBusKey = keyof AudioBusVolumes;

export interface ScreensCallbacks {
  onNewGame: () => void;
  onContinueGame: () => void;
  onAdvanceDialogue: () => void;
  onResumeGame: () => void;
  onReturnToTitle: () => void;
  onRespawnAtInn: () => void;
  onContinueAfterVictory: () => void;
  onSetWeather: (condition: 'auto' | 'clear' | 'fog' | 'storm') => void;
  onSetAudioBus?: (bus: PauseAudioBusKey, volume: number) => void;
  onToggleMute?: () => void;
  onSetScreenShake?: (intensity: number) => void;
  onSetWildlifeDensity?: (density: WildlifeDensity) => void;
  onSetShowDamageNumbers?: (enabled: boolean) => void;
  onSetGraphicsQuality?: (quality: GraphicsQualityPreset) => void;
  onSetBloomEnabled?: (enabled: boolean) => void;
  onSetSsaoEnabled?: (enabled: boolean) => void;
  onSetTiltShiftEnabled?: (enabled: boolean) => void;
  onSetParticleDensity?: (density: number) => void;
}

const PAUSE_AUDIO_BUSES: ReadonlyArray<{ key: PauseAudioBusKey; label: string }> = [
  { key: 'master', label: 'Principal' },
  { key: 'music', label: 'Musique' },
  { key: 'sfx', label: 'Effets SFX' },
  { key: 'ambience', label: 'Ambiance & Météo' },
];

const WILDLIFE_OPTIONS: ReadonlyArray<{ value: WildlifeDensity; label: string }> = [
  { value: 'low', label: 'Faible' },
  { value: 'normal', label: 'Normal' },
  { value: 'high', label: 'Élevée' },
];

const GRAPHICS_QUALITY_OPTIONS: ReadonlyArray<{
  value: GraphicsQualityPreset;
  label: string;
}> = [
  { value: 'ultra', label: 'Ultra' },
  { value: 'high', label: 'Élevé' },
  { value: 'medium', label: 'Moyen' },
  { value: 'performance', label: 'Perf.' },
];

function encodeSvg(svg: string): string {
  return `data:image/svg+xml,${encodeURIComponent(svg)}`;
}

// Portraits SVG par défaut pour les 7 personnages (remplaçables via setPortrait)
const DEFAULT_PORTRAITS: Record<SpeakerPortraitId, string> = {
  miaou_sprit: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#182c4f"/>
      <circle cx="48" cy="52" r="36" fill="rgba(123,227,255,0.25)"/>
      <ellipse cx="48" cy="18" rx="19" ry="5.5" fill="none" stroke="#ffe166" stroke-width="3.5"/>
      <path d="M48 24 C63 34 70 46 68 60 C66 72 56 80 48 86 C42 78 30 70 28 58 C26 45 34 34 48 24 Z" fill="#a8f2ff" stroke="#2c699a" stroke-width="2.5"/>
      <ellipse cx="24" cy="54" rx="6.5" ry="11" fill="#bef7ff" stroke="#2c699a" stroke-width="2"/>
      <ellipse cx="72" cy="54" rx="6.5" ry="11" fill="#bef7ff" stroke="#2c699a" stroke-width="2"/>
      <ellipse cx="40" cy="49" rx="4.2" ry="5.8" fill="#ffe875" stroke="#1b3358" stroke-width="2"/>
      <ellipse cx="56" cy="49" rx="4.2" ry="5.8" fill="#ffe875" stroke="#1b3358" stroke-width="2"/>
      <circle cx="40" cy="48" r="1.8" fill="#ffffff"/>
      <circle cx="56" cy="48" r="1.8" fill="#ffffff"/>
    </svg>`,
  ),
  mayor_moustache: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#543828"/>
      <path d="M36 20 C24 24 18 42 18 68 L34 68 C34 46 38 30 46 22 Z" fill="#522c1e" stroke="#2b1710" stroke-width="2.5"/>
      <ellipse cx="46" cy="16" rx="10" ry="6" fill="#f0f4f8" stroke="#2b1710" stroke-width="2"/>
      <path d="M26 92 L34 66 L62 66 L70 92 Z" fill="#c41e28" stroke="#2b1710" stroke-width="2.5"/>
      <path d="M36 66 L48 86 L60 66" fill="none" stroke="#f2f4f7" stroke-width="4"/>
      <ellipse cx="48" cy="46" rx="16" ry="19" fill="#f5d6c3" stroke="#2b1710" stroke-width="2.5"/>
      <path d="M30 42 C30 24 66 24 66 42 C66 52 63 60 60 64 C61 50 58 38 48 36 C38 38 35 50 36 64 C33 60 30 52 30 42 Z" fill="#5c3222" stroke="#2b1710" stroke-width="2.2"/>
      <ellipse cx="42" cy="46" rx="3.2" ry="2.4" fill="#3b1d12"/>
      <ellipse cx="54" cy="46" rx="3.2" ry="2.4" fill="#3b1d12"/>
      <path d="M44 56 Q48 59 52 56" fill="none" stroke="#c95b55" stroke-width="2.2" stroke-linecap="round"/>
    </svg>`,
  ),
  kit_chat: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#5e321e"/>
      <path d="M22 44 L28 18 L43 32 L53 32 L68 18 L74 44 C76 64 64 78 48 78 C32 78 20 64 22 44 Z" fill="#6e5a50" stroke="#2b1e16" stroke-width="3"/>
      <rect x="24" y="34" width="48" height="9" rx="4" fill="#f2be42" stroke="#2b1e16" stroke-width="2.4"/>
      <circle cx="37" cy="53" r="4.2" fill="#2b1e16"/>
      <circle cx="59" cy="53" r="4.2" fill="#2b1e16"/>
      <polygon points="48,58 44,62 52,62" fill="#d97b7b"/>
    </svg>`,
  ),
  innkeeper: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#704a30"/>
      <path d="M22 44 L28 18 L43 32 L53 32 L68 18 L74 44 C76 64 64 78 48 78 C32 78 20 64 22 44 Z" fill="#f5d5b0" stroke="#2b1e16" stroke-width="3"/>
      <path d="M32 52 Q37 47 42 52 M54 52 Q59 47 64 52" fill="none" stroke="#2b1e16" stroke-width="3" stroke-linecap="round"/>
      <path d="M43 63 Q48 67 53 63" fill="none" stroke="#2b1e16" stroke-width="2.5" stroke-linecap="round"/>
    </svg>`,
  ),
  hero: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#5e8d50"/>
      <path d="M22 42 L28 16 L43 31 L53 31 L68 16 L74 42 C77 62 66 78 48 78 C30 78 19 62 22 42 Z" fill="#e98d3c" stroke="#2b1e16" stroke-width="3.5"/>
      <path d="M21 37 Q48 27 75 37 L73 45 Q48 36 23 45 Z" fill="#d93d3d" stroke="#2b1e16" stroke-width="2.5"/>
      <circle cx="37" cy="52" r="4.5" fill="#2b1e16"/>
      <circle cx="59" cy="52" r="4.5" fill="#2b1e16"/>
      <polygon points="48,57 44,61 52,61" fill="#d45555"/>
    </svg>`,
  ),
  boss_rat_king: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#2b1d45"/>
      <circle cx="24" cy="34" r="14" fill="#8b6ec4" stroke="#2b1e16" stroke-width="3"/>
      <circle cx="72" cy="34" r="14" fill="#8b6ec4" stroke="#2b1e16" stroke-width="3"/>
      <ellipse cx="48" cy="55" rx="26" ry="24" fill="#a286d9" stroke="#2b1e16" stroke-width="3"/>
      <polygon points="30,34 36,16 48,26 60,16 66,34" fill="#f5c542" stroke="#2b1e16" stroke-width="2.5"/>
      <circle cx="39" cy="52" r="4" fill="#ffe14d"/>
      <circle cx="57" cy="52" r="4" fill="#ffe14d"/>
    </svg>`,
  ),
  boss_dragon_claw: encodeSvg(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
      <rect width="96" height="96" fill="#3a1219"/>
      <path d="M18 28 L34 12 L42 30 L54 30 L62 12 L78 28 L72 68 C66 79 30 79 24 68 Z" fill="#b5283a" stroke="#2b1e16" stroke-width="3.2"/>
      <polygon points="24,26 14,10 34,20" fill="#f4b942" stroke="#2b1e16" stroke-width="2.4"/>
      <polygon points="72,26 82,10 62,20" fill="#f4b942" stroke="#2b1e16" stroke-width="2.4"/>
      <polygon points="34,48 44,53 35,56" fill="#ffe047"/>
      <polygon points="62,48 52,53 61,56" fill="#ffe047"/>
      <path d="M35 66 Q48 61 61 66" fill="none" stroke="#ffd88a" stroke-width="3" stroke-linecap="round"/>
    </svg>`,
  ),
};

function formatPlayTime(seconds: number): string {
  const total = Math.max(0, Math.floor(seconds));
  const hrs = Math.floor(total / 3600);
  const mins = Math.floor((total % 3600) / 60);
  const secs = total % 60;
  const pad = (n: number) => String(n).padStart(2, '0');
  if (hrs > 0) {
    return `${hrs}h ${pad(mins)}m ${pad(secs)}s`;
  }
  return `${mins} min ${pad(secs)} s`;
}

export function getZoneBannerName(
  zoneId: ZoneId | undefined,
  islandId?: IslandId,
): string {
  if (!zoneId || zoneId === 'overworld') {
    if (islandId && islandId !== 'felingard') {
      return NEW_ISLANDS[islandId].name;
    }
    return 'Île de Félingard';
  }
  return DUNGEONS[zoneId].name;
}

/**
 * Contrôleur des écrans pleins et dialogues :
 * - Écran Titre transparent sur scène 2.5D animée
 * - Boîte de Dialogue VF avec portraits
 * - Menu Pause (Échap)
 * - Fondu de transition entre zones & sieste à l'Auberge (« Zzz... Miaou ! »)
 * - Écran de Défaite (« Chat-astrophe ! »)
 * - Écran de Victoire (« Légende de Félingard ! »)
 */
export class ScreensController {
  private readonly container: HTMLElement;
  private readonly callbacks: ScreensCallbacks;
  private readonly portraits: Record<SpeakerPortraitId, string> = {
    ...DEFAULT_PORTRAITS,
  };

  private readonly rootEl: HTMLDivElement;

  // Écran Titre
  private readonly titleEl: HTMLDivElement;
  private readonly continueBtn: HTMLButtonElement;

  // Boîte de Dialogue
  private readonly dialogueWrap: HTMLDivElement;
  private readonly dialoguePortraitBox: HTMLDivElement;
  private readonly dialoguePortraitImg: HTMLImageElement;
  private readonly dialogueSpeaker: HTMLSpanElement;
  private readonly dialogueProgress: HTMLSpanElement;
  private readonly dialogueText: HTMLParagraphElement;
  private readonly dragonFacial = new DragonPortraitFacialController();
  private lastUpdatePerfMs = 0;

  // Menu Pause & Options
  private readonly pauseEl: HTMLDivElement;
  private readonly pauseMuteBtn: HTMLButtonElement;
  private readonly pauseAudioSliders: Record<
    PauseAudioBusKey,
    { input: HTMLInputElement; valueEl: HTMLSpanElement }
  >;
  private readonly screenShakeInput: HTMLInputElement;
  private readonly screenShakeValueEl: HTMLSpanElement;
  private readonly wildlifeButtons: Record<WildlifeDensity, HTMLButtonElement>;
  private readonly damageNumbersBtn: HTMLButtonElement;
  private readonly graphicsQualityButtons: Record<GraphicsQualityPreset, HTMLButtonElement>;
  private readonly bloomToggleBtn: HTMLButtonElement;
  private readonly ssaoToggleBtn: HTMLButtonElement;
  private readonly tiltShiftToggleBtn: HTMLButtonElement;
  private readonly particleDensityInput: HTMLInputElement;
  private readonly particleDensityValueEl: HTMLSpanElement;
  private readonly onTitleKeyDown: (e: KeyboardEvent) => void;

  // Écran Défaite
  private readonly defeatEl: HTMLDivElement;

  // Écran Victoire
  private readonly victoryEl: HTMLDivElement;
  private readonly victoryTimeVal: HTMLSpanElement;
  private readonly victoryLevelVal: HTMLSpanElement;
  private readonly victoryEnemiesVal: HTMLSpanElement;
  private readonly victoryChestsVal: HTMLSpanElement;

  // Fondu de transition & bannière de zone découplée
  private readonly transitionEl: HTMLDivElement;
  private readonly transitionTextEl: HTMLDivElement;
  private readonly zoneBannerEl: HTMLDivElement;

  private hasSave = false;
  private lastScreen: ScreenMode | null = null;
  private lastPauseVisible = false;
  private lastOptionsKey = '';
  private lastDialogueKey = '';
  private lastVictoryStatsKey = '';
  private lastFadeValue = -1;

  // Override temporaire du texte et fondu manuel (ex: sieste à l'Auberge)
  private transitionLabel = '';
  private manualFadeActive = false;
  private manualFadeTimer: number | null = null;
  private labelClearTimer: number | null = null;
  private zoneBannerHoldTimer: number | null = null;
  private zoneBannerClearTimer: number | null = null;

  constructor(container: HTMLElement, callbacks: ScreensCallbacks) {
    this.container = container;
    this.callbacks = callbacks;

    this.rootEl = document.createElement('div');
    this.rootEl.className = 'screen-root';

    // ========================================================================
    // 1. ÉCRAN TITRE (transparent sur scène 2.5D animée)
    // ========================================================================
    this.titleEl = document.createElement('div');
    this.titleEl.className = 'title-screen is-hidden';

    const banner = document.createElement('div');
    banner.className = 'title-hero-banner';
    banner.innerHTML = `
      <div class="title-crest-wrap" aria-hidden="true">
        <svg class="title-crest" viewBox="0 0 96 96" aria-hidden="true">
          <circle cx="48" cy="48" r="44" fill="#3b2214" stroke="#f2be42" stroke-width="4.5"/>
          <path d="M22 46 L29 18 L43 32 L53 32 L67 18 L74 46 C76 64 64 78 48 78 C32 78 20 64 22 46 Z" fill="#e98d3c" stroke="#2b1e16" stroke-width="3.5"/>
          <polygon points="33,24 40,10 48,19 56,10 63,24" fill="#ffe07a" stroke="#2b1e16" stroke-width="2.5"/>
          <circle cx="38" cy="52" r="4.5" fill="#2b1e16"/>
          <circle cx="58" cy="52" r="4.5" fill="#2b1e16"/>
          <polygon points="48,58 44,62 52,62" fill="#d45555"/>
        </svg>
        <div class="title-crest-sheen"></div>
      </div>
      <h1 class="title-main">Les Chroniques de Félingard</h1>
      <div class="title-divider" aria-hidden="true"></div>
      <p class="title-sub">L'Éveil du Sang-de-Dragon — Action-RPG 3D Stylisé</p>
    `;

    const titleActions = document.createElement('div');
    titleActions.className = 'title-actions';

    const newGameBtn = document.createElement('button');
    newGameBtn.type = 'button';
    newGameBtn.className = 'wood-btn wood-btn--gold';
    newGameBtn.dataset.start = 'true';
    newGameBtn.textContent = '⚔️ Nouvelle Partie';
    newGameBtn.addEventListener('click', () => this.callbacks.onNewGame());

    this.continueBtn = document.createElement('button');
    this.continueBtn.type = 'button';
    this.continueBtn.className = 'wood-btn';
    this.continueBtn.textContent = '📜 Continuer';
    this.continueBtn.disabled = true;
    this.continueBtn.title = 'Aucune sauvegarde trouvée';
    this.continueBtn.addEventListener('click', () => {
      if (this.hasSave) {
        this.callbacks.onContinueGame();
      }
    });

    titleActions.append(newGameBtn, this.continueBtn);

    const controlsMemo = document.createElement('div');
    controlsMemo.className = 'controls-memo';
    controlsMemo.innerHTML = `
      <div class="controls-memo-title">Commandes — AZERTY • QWERTY • Souris • Manette</div>
      <div class="controls-memo-grid">
        <span class="controls-memo-item"><span class="controls-memo-keys">ZQSD / WASD / Flèches / Stick G</span> Déplacer</span>
        <span class="controls-memo-item"><span class="controls-memo-keys">Clic G / Espace / J / A</span> Attaque (+PM)</span>
        <span class="controls-memo-item"><span class="controls-memo-keys">Clic D / Maj / K / B</span> Roulade</span>
        <span class="controls-memo-item"><span class="controls-memo-keys">1-7 / A E R F C V X / Gâchettes</span> Sorts</span>
        <span class="controls-memo-item"><span class="controls-memo-keys">E / Entrée / X</span> Interagir</span>
        <span class="controls-memo-item"><span class="controls-memo-keys">I</span> Inventaire • <span class="controls-memo-keys">M</span> Carte • <span class="controls-memo-keys">Échap</span> Pause</span>
      </div>
    `;

    this.titleEl.append(banner, titleActions, controlsMemo);

    // ========================================================================
    // 2. BOÎTE DE DIALOGUE
    // ========================================================================
    this.dialogueWrap = document.createElement('div');
    this.dialogueWrap.className = 'dialogue-wrap is-hidden';

    const dialogueBox = document.createElement('div');
    dialogueBox.className = 'parchment-panel dialogue-box';
    dialogueBox.addEventListener('click', (e) => {
      e.stopPropagation();
      this.callbacks.onAdvanceDialogue();
    });

    this.dialoguePortraitBox = document.createElement('div');
    this.dialoguePortraitBox.className = 'dialogue-portrait';
    this.dialoguePortraitImg = document.createElement('img');
    this.dialoguePortraitImg.alt = 'Portrait du personnage';
    const dragonEyelids = document.createElement('div');
    dragonEyelids.className = 'dialogue-dragon-eyelids';
    dragonEyelids.setAttribute('aria-hidden', 'true');
    const dragonMouth = document.createElement('div');
    dragonMouth.className = 'dialogue-dragon-mouth';
    dragonMouth.setAttribute('aria-hidden', 'true');
    this.dialoguePortraitBox.append(
      this.dialoguePortraitImg,
      dragonEyelids,
      dragonMouth,
    );

    const contentCol = document.createElement('div');
    contentCol.className = 'dialogue-content';

    const diagHeader = document.createElement('div');
    diagHeader.className = 'dialogue-header';
    this.dialogueSpeaker = document.createElement('span');
    this.dialogueSpeaker.className = 'dialogue-speaker';
    this.dialogueProgress = document.createElement('span');
    this.dialogueProgress.className = 'dialogue-progress';
    diagHeader.append(this.dialogueSpeaker, this.dialogueProgress);

    this.dialogueText = document.createElement('p');
    this.dialogueText.className = 'dialogue-text';

    const diagFooter = document.createElement('div');
    diagFooter.className = 'dialogue-footer';
    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'wood-btn wood-btn--gold wood-btn--small';
    nextBtn.textContent = 'Continuer [E / Espace]';
    nextBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      this.callbacks.onAdvanceDialogue();
    });
    diagFooter.appendChild(nextBtn);

    contentCol.append(diagHeader, this.dialogueText, diagFooter);
    dialogueBox.append(this.dialoguePortraitBox, contentCol);
    this.dialogueWrap.appendChild(dialogueBox);

    // ========================================================================
    // 3. MENU PAUSE & OPTIONS (Audio 4-bus, Screen-Shake, Faune, Dégâts, Météo)
    // ========================================================================
    this.pauseEl = document.createElement('div');
    this.pauseEl.className = 'center-screen-overlay is-hidden';

    const pauseCard = document.createElement('div');
    pauseCard.className = 'parchment-panel center-screen-card pause-options-card';
    pauseCard.innerHTML = `
      <h2 class="center-screen-title">Pause & Options</h2>
      <p class="center-screen-desc">
        Prenez le temps de faire votre toilette et d'ajuster vos réglages, jeune Chat-valier.
      </p>
    `;

    const optionsGrid = document.createElement('div');
    optionsGrid.className = 'pause-options-grid';

    // Colonne 1 : Mixeur Audio 4 bus + Muet
    const audioBox = document.createElement('div');
    audioBox.className = 'pause-options-section';

    const audioHeader = document.createElement('div');
    audioHeader.className = 'pause-section-header';
    const audioTitle = document.createElement('h3');
    audioTitle.className = 'pause-section-title';
    audioTitle.textContent = '🔊 Mixeur Audio';

    this.pauseMuteBtn = document.createElement('button');
    this.pauseMuteBtn.type = 'button';
    this.pauseMuteBtn.className = 'wood-btn wood-btn--small pause-mute-btn';
    this.pauseMuteBtn.textContent = '🔊 Son actif';
    this.pauseMuteBtn.addEventListener('click', () => {
      this.callbacks.onToggleMute?.();
    });
    audioHeader.append(audioTitle, this.pauseMuteBtn);
    audioBox.appendChild(audioHeader);

    const pauseAudioMap = {} as Record<
      PauseAudioBusKey,
      { input: HTMLInputElement; valueEl: HTMLSpanElement }
    >;
    for (const bus of PAUSE_AUDIO_BUSES) {
      const row = document.createElement('label');
      row.className = 'options-slider-row';

      const head = document.createElement('div');
      head.className = 'options-slider-head';
      const lbl = document.createElement('span');
      lbl.textContent = bus.label;
      const valEl = document.createElement('span');
      valEl.className = 'options-slider-val';
      valEl.textContent = bus.key === 'master' ? '85 %' : '100 %';
      head.append(lbl, valEl);

      const input = document.createElement('input');
      input.type = 'range';
      input.min = '0';
      input.max = '100';
      input.step = '1';
      input.value = bus.key === 'master' ? '85' : '100';
      input.className = 'felingard-range';
      input.dataset.pauseAudioBus = bus.key;
      input.setAttribute('aria-label', `Volume ${bus.label}`);
      input.addEventListener('input', () => {
        const pct = Math.max(0, Math.min(100, Number(input.value) || 0));
        valEl.textContent = `${pct} %`;
        this.callbacks.onSetAudioBus?.(bus.key, pct / 100);
      });

      row.append(head, input);
      audioBox.appendChild(row);
      pauseAudioMap[bus.key] = { input, valueEl: valEl };
    }
    this.pauseAudioSliders = pauseAudioMap;

    // Colonne 2 : Confort & Gameplay (Screen-Shake, Faune, Chiffres de dégâts, Météo)
    const gameplayBox = document.createElement('div');
    gameplayBox.className = 'pause-options-section';

    const gameplayTitle = document.createElement('h3');
    gameplayTitle.className = 'pause-section-title';
    gameplayTitle.textContent = '⚙️ Confort & Monde';
    gameplayBox.appendChild(gameplayTitle);

    // Screen-Shake 0 % - 100 %
    const shakeRow = document.createElement('label');
    shakeRow.className = 'options-slider-row';
    const shakeHead = document.createElement('div');
    shakeHead.className = 'options-slider-head';
    const shakeLabel = document.createElement('span');
    shakeLabel.textContent = 'Intensité Screen-Shake';
    this.screenShakeValueEl = document.createElement('span');
    this.screenShakeValueEl.className = 'options-slider-val';
    this.screenShakeValueEl.textContent = '100 %';
    shakeHead.append(shakeLabel, this.screenShakeValueEl);

    this.screenShakeInput = document.createElement('input');
    this.screenShakeInput.type = 'range';
    this.screenShakeInput.min = '0';
    this.screenShakeInput.max = '100';
    this.screenShakeInput.step = '5';
    this.screenShakeInput.value = '100';
    this.screenShakeInput.className = 'felingard-range';
    this.screenShakeInput.setAttribute('aria-label', 'Intensité Screen-Shake');
    this.screenShakeInput.addEventListener('input', () => {
      const pct = Math.max(0, Math.min(100, Number(this.screenShakeInput.value) || 0));
      this.screenShakeValueEl.textContent = `${pct} %`;
      this.callbacks.onSetScreenShake?.(pct / 100);
    });
    shakeRow.append(shakeHead, this.screenShakeInput);
    gameplayBox.appendChild(shakeRow);

    // Densité de faune (Faible / Normal / Élevée)
    const wildlifeRow = document.createElement('div');
    wildlifeRow.className = 'options-control-row';
    const wildlifeLabel = document.createElement('span');
    wildlifeLabel.className = 'options-control-label';
    wildlifeLabel.textContent = 'Densité de faune';
    const wildlifeSegmented = document.createElement('div');
    wildlifeSegmented.className = 'options-segmented';
    wildlifeSegmented.setAttribute('role', 'group');
    wildlifeSegmented.setAttribute('aria-label', 'Densité de faune');
    const wildlifeMap = {} as Record<WildlifeDensity, HTMLButtonElement>;
    for (const opt of WILDLIFE_OPTIONS) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'options-seg-btn';
      btn.textContent = opt.label;
      btn.dataset.wildlifeDensity = opt.value;
      btn.addEventListener('click', () => {
        this.callbacks.onSetWildlifeDensity?.(opt.value);
      });
      wildlifeSegmented.appendChild(btn);
      wildlifeMap[opt.value] = btn;
    }
    this.wildlifeButtons = wildlifeMap;
    wildlifeRow.append(wildlifeLabel, wildlifeSegmented);
    gameplayBox.appendChild(wildlifeRow);

    // Chiffres de dégâts (Activé / Désactivé)
    const dmgRow = document.createElement('div');
    dmgRow.className = 'options-control-row options-control-row--inline';
    const dmgLabel = document.createElement('span');
    dmgLabel.className = 'options-control-label';
    dmgLabel.textContent = 'Chiffres de dégâts';
    this.damageNumbersBtn = document.createElement('button');
    this.damageNumbersBtn.type = 'button';
    this.damageNumbersBtn.className = 'options-toggle-btn is-on';
    this.damageNumbersBtn.textContent = 'Activé';
    this.damageNumbersBtn.setAttribute('aria-pressed', 'true');
    this.damageNumbersBtn.addEventListener('click', () => {
      const next = this.damageNumbersBtn.getAttribute('aria-pressed') !== 'true';
      this.callbacks.onSetShowDamageNumbers?.(next);
    });
    dmgRow.append(dmgLabel, this.damageNumbersBtn);
    gameplayBox.appendChild(dmgRow);

    // Météo
    const weatherLabel = document.createElement('label');
    weatherLabel.className = 'pause-weather-row';
    weatherLabel.innerHTML = '<span>Météo</span>';
    const weatherSelect = document.createElement('select');
    weatherSelect.setAttribute('aria-label', 'Choisir la météo');
    weatherSelect.innerHTML = `
      <option value="auto">Automatique</option>
      <option value="clear">Beau temps</option>
      <option value="fog">Brouillard</option>
      <option value="storm">Tempête</option>`;
    weatherSelect.addEventListener('change', () => {
      this.callbacks.onSetWeather(weatherSelect.value as 'auto' | 'clear' | 'fog' | 'storm');
    });
    weatherLabel.appendChild(weatherSelect);
    gameplayBox.appendChild(weatherLabel);

    // Section 3 (pleine largeur) : Graphismes PC (Qualité 3D, Post-Processing, Particules)
    const graphicsBox = document.createElement('div');
    graphicsBox.className = 'pause-options-section pause-options-section--wide';

    const graphicsTitle = document.createElement('h3');
    graphicsTitle.className = 'pause-section-title';
    graphicsTitle.textContent = '🖥️ Graphismes PC & Post-Processing 3D';
    graphicsBox.appendChild(graphicsTitle);

    const qualityRow = document.createElement('div');
    qualityRow.className = 'options-control-row';
    const qualityLabel = document.createElement('span');
    qualityLabel.className = 'options-control-label';
    qualityLabel.textContent = 'Qualité globale (Ombres PBR, Pixel Ratio, Post-FX)';
    const qualitySegmented = document.createElement('div');
    qualitySegmented.className = 'options-segmented options-segmented--4';
    qualitySegmented.setAttribute('role', 'group');
    qualitySegmented.setAttribute('aria-label', 'Qualité graphique PC');
    const qualityMap = {} as Record<GraphicsQualityPreset, HTMLButtonElement>;
    for (const opt of GRAPHICS_QUALITY_OPTIONS) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'options-seg-btn';
      btn.textContent = opt.label;
      btn.dataset.graphicsQuality = opt.value;
      btn.addEventListener('click', () => {
        this.callbacks.onSetGraphicsQuality?.(opt.value);
      });
      qualitySegmented.appendChild(btn);
      qualityMap[opt.value] = btn;
    }
    this.graphicsQualityButtons = qualityMap;
    qualityRow.append(qualityLabel, qualitySegmented);
    graphicsBox.appendChild(qualityRow);

    const fxTogglesGrid = document.createElement('div');
    fxTogglesGrid.className = 'options-fx-grid';

    const makeFxToggle = (
      label: string,
      dataAttr: string,
      onToggle: (next: boolean) => void,
    ): HTMLButtonElement => {
      const row = document.createElement('div');
      row.className = 'options-control-row options-control-row--inline';
      const lbl = document.createElement('span');
      lbl.className = 'options-control-label';
      lbl.textContent = label;
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'options-toggle-btn is-on';
      btn.textContent = 'Activé';
      btn.dataset.graphicsToggle = dataAttr;
      btn.setAttribute('aria-pressed', 'true');
      btn.addEventListener('click', () => {
        const next = btn.getAttribute('aria-pressed') !== 'true';
        onToggle(next);
      });
      row.append(lbl, btn);
      fxTogglesGrid.appendChild(row);
      return btn;
    };

    this.bloomToggleBtn = makeFxToggle('Bloom HDR', 'bloom', (next) =>
      this.callbacks.onSetBloomEnabled?.(next),
    );
    this.ssaoToggleBtn = makeFxToggle('Ombres SSAO', 'ssao', (next) =>
      this.callbacks.onSetSsaoEnabled?.(next),
    );
    this.tiltShiftToggleBtn = makeFxToggle('Tilt-Shift 3D', 'tiltshift', (next) =>
      this.callbacks.onSetTiltShiftEnabled?.(next),
    );
    graphicsBox.appendChild(fxTogglesGrid);

    const particleRow = document.createElement('label');
    particleRow.className = 'options-slider-row';
    const particleHead = document.createElement('div');
    particleHead.className = 'options-slider-head';
    const particleLabel = document.createElement('span');
    particleLabel.textContent = 'Densité des particules VFX';
    this.particleDensityValueEl = document.createElement('span');
    this.particleDensityValueEl.className = 'options-slider-val';
    this.particleDensityValueEl.textContent = '100 %';
    particleHead.append(particleLabel, this.particleDensityValueEl);

    this.particleDensityInput = document.createElement('input');
    this.particleDensityInput.type = 'range';
    this.particleDensityInput.min = '50';
    this.particleDensityInput.max = '150';
    this.particleDensityInput.step = '10';
    this.particleDensityInput.value = '100';
    this.particleDensityInput.className = 'felingard-range';
    this.particleDensityInput.setAttribute('aria-label', 'Densité des particules VFX');
    this.particleDensityInput.addEventListener('input', () => {
      const pct = Math.max(50, Math.min(150, Number(this.particleDensityInput.value) || 100));
      this.particleDensityValueEl.textContent = `${pct} %`;
      this.callbacks.onSetParticleDensity?.(pct / 100);
    });
    particleRow.append(particleHead, this.particleDensityInput);
    graphicsBox.appendChild(particleRow);

    optionsGrid.append(audioBox, gameplayBox, graphicsBox);

    const saveNote = document.createElement('div');
    saveNote.className = 'center-screen-note pause-save-note';
    saveNote.innerHTML = `
      🛏️ <strong>Sauvegarde à l'Auberge</strong> : Reposez-vous à
      <em>l'Auberge du Coussin Doux</em> à Miaou-bourg pour restaurer 100 % de vos PV/PM
      et enregistrer votre partie. Vos options audio et gameplay sont sauvegardées automatiquement.
    `;

    const pauseButtons = document.createElement('div');
    pauseButtons.className = 'center-screen-buttons';
    const resumeBtn = document.createElement('button');
    resumeBtn.type = 'button';
    resumeBtn.className = 'wood-btn wood-btn--gold';
    resumeBtn.textContent = '▶ Reprendre';
    resumeBtn.addEventListener('click', () => this.callbacks.onResumeGame());

    const returnTitleBtn = document.createElement('button');
    returnTitleBtn.type = 'button';
    returnTitleBtn.className = 'wood-btn wood-btn--secondary';
    returnTitleBtn.textContent = 'Retour au Titre';
    returnTitleBtn.addEventListener('click', () => this.callbacks.onReturnToTitle());

    pauseButtons.append(resumeBtn, returnTitleBtn);
    pauseCard.append(optionsGrid, saveNote, pauseButtons);
    this.pauseEl.appendChild(pauseCard);

    // ========================================================================
    // 4. ÉCRAN DE DÉFAITE (« Chat-astrophe ! »)
    // ========================================================================
    this.defeatEl = document.createElement('div');
    this.defeatEl.className = 'center-screen-overlay is-hidden';

    const defeatCard = document.createElement('div');
    defeatCard.className = 'parchment-panel center-screen-card';
    defeatCard.innerHTML = `
      <div style="font-size: 46px;" aria-hidden="true">😿</div>
      <h2 class="center-screen-title center-screen-title--defeat">Chat-astrophe !</h2>
      <p class="center-screen-desc">
        Vous avez été terrassé, mais Miaou-sprit vous a ramené en lieu sûr avant la neuvième vie !
      </p>
      <div class="center-screen-note">
        ✨ Ne vous inquiétez pas : votre <strong>niveau</strong>, votre <strong>or</strong>,
        vos <strong>équipements</strong> et vos <strong>quêtes</strong> sont intégralement conservés.
      </div>
    `;

    const defeatBtns = document.createElement('div');
    defeatBtns.className = 'center-screen-buttons';
    const respawnBtn = document.createElement('button');
    respawnBtn.type = 'button';
    respawnBtn.className = 'wood-btn wood-btn--gold';
    respawnBtn.textContent = "🛏️ Se réveiller à l'Auberge";
    respawnBtn.addEventListener('click', () => this.callbacks.onRespawnAtInn());
    defeatBtns.appendChild(respawnBtn);
    defeatCard.appendChild(defeatBtns);
    this.defeatEl.appendChild(defeatCard);

    // ========================================================================
    // 5. ÉCRAN DE VICTOIRE (« Légende de Félingard ! »)
    // ========================================================================
    this.victoryEl = document.createElement('div');
    this.victoryEl.className =
      'center-screen-overlay center-screen-overlay--victory is-hidden';

    const victoryCard = document.createElement('div');
    victoryCard.className = 'parchment-panel center-screen-card';

    const victoryHead = document.createElement('div');
    victoryHead.innerHTML = `
      <div style="font-size: 48px; margin-bottom: 4px;" aria-hidden="true">👑</div>
      <h2 class="center-screen-title center-screen-title--victory">Légende de Félingard !</h2>
      <p class="center-screen-desc" style="margin-top:6px;">
        Drak-Miaou, le Dragon-Griffe, a été vaincu ! Tout Félingard célèbre votre héroïsme félin.
      </p>
    `;

    const statsGrid = document.createElement('div');
    statsGrid.className = 'victory-stats-grid';

    this.victoryTimeVal = this.createVictoryStatBox(statsGrid, 'Temps de jeu', '0 min 00 s');
    this.victoryLevelVal = this.createVictoryStatBox(statsGrid, 'Niveau atteint', 'Niv. 1');
    this.victoryEnemiesVal = this.createVictoryStatBox(statsGrid, 'Ennemis vaincus', '0');
    this.victoryChestsVal = this.createVictoryStatBox(statsGrid, 'Coffres ouverts', '0');

    const victoryBtns = document.createElement('div');
    victoryBtns.className = 'center-screen-buttons';

    const keepExploringBtn = document.createElement('button');
    keepExploringBtn.type = 'button';
    keepExploringBtn.className = 'wood-btn wood-btn--gold';
    keepExploringBtn.textContent = "🧭 Continuer l'exploration";
    keepExploringBtn.addEventListener('click', () =>
      this.callbacks.onContinueAfterVictory(),
    );

    const restartBtn = document.createElement('button');
    restartBtn.type = 'button';
    restartBtn.className = 'wood-btn wood-btn--secondary';
    restartBtn.textContent = '⚔️ Nouvelle Partie';
    restartBtn.addEventListener('click', () => this.callbacks.onNewGame());

    victoryBtns.append(keepExploringBtn, restartBtn);
    victoryCard.append(victoryHead, statsGrid, victoryBtns);
    this.victoryEl.appendChild(victoryCard);

    // ========================================================================
    // 6. FONDU DE TRANSITION (Zones / Auberge)
    // ========================================================================
    this.transitionEl = document.createElement('div');
    this.transitionEl.className = 'transition-overlay';
    this.transitionTextEl = document.createElement('div');
    this.transitionTextEl.className = 'transition-text';
    this.transitionEl.appendChild(this.transitionTextEl);

    // Bannière dédiée aux transitions de zone (découplée du fondu noir 0.45s)
    this.zoneBannerEl = document.createElement('div');
    this.zoneBannerEl.className = 'transition-text';
    this.zoneBannerEl.style.position = 'fixed';
    this.zoneBannerEl.style.left = '50%';
    this.zoneBannerEl.style.top = '26%';
    this.zoneBannerEl.style.transform = 'translate(-50%, -56%)';
    this.zoneBannerEl.style.zIndex = '92';
    this.zoneBannerEl.style.pointerEvents = 'none';
    this.zoneBannerEl.style.opacity = '0';
    this.zoneBannerEl.style.transition = 'opacity 0.42s ease, transform 0.42s ease';
    this.zoneBannerEl.style.textShadow =
      '0 3px 14px rgba(0, 0, 0, 0.95), 0 0 24px rgba(20, 11, 7, 0.9)';

    this.rootEl.append(
      this.titleEl,
      this.dialogueWrap,
      this.pauseEl,
      this.defeatEl,
      this.victoryEl,
      this.transitionEl,
      this.zoneBannerEl,
    );
    this.container.appendChild(this.rootEl);

    this.onTitleKeyDown = (e: KeyboardEvent) => {
      if (this.lastScreen !== 'title') return;
      if (e.code === 'Enter' || e.code === 'Space') {
        e.preventDefault();
        this.callbacks.onNewGame();
      }
    };
    if (typeof window !== 'undefined') {
      window.addEventListener('keydown', this.onTitleKeyDown);
    }
  }

  public setHasSave(hasSave: boolean): void {
    this.hasSave = hasSave;
    this.continueBtn.disabled = !hasSave;
    this.continueBtn.title = hasSave
      ? 'Reprendre votre aventure sauvegardée'
      : 'Aucune sauvegarde trouvée';
  }

  public syncAudioPrefs(prefs: AudioPrefs): void {
    this.pauseMuteBtn.textContent = prefs.muted ? '🔇 Muet (Actif)' : '🔊 Son actif';
    this.pauseMuteBtn.classList.toggle('is-muted', prefs.muted);
    for (const bus of PAUSE_AUDIO_BUSES) {
      const ref = this.pauseAudioSliders[bus.key];
      const pct = Math.round(Math.max(0, Math.min(1, prefs[bus.key])) * 100);
      const pctStr = String(pct);
      if (ref.input.value !== pctStr) {
        ref.input.value = pctStr;
      }
      ref.valueEl.textContent = `${pct} %`;
    }
  }

  public setPortrait(id: SpeakerPortraitId, dataUrl: string): void {
    if (!dataUrl) return;
    this.portraits[id] = dataUrl;
    this.lastDialogueKey = '';
  }

  public setPortraits(portraits: Partial<Record<SpeakerPortraitId, string>>): void {
    for (const [key, value] of Object.entries(portraits)) {
      if (value) {
        this.portraits[key as SpeakerPortraitId] = value;
      }
    }
    this.lastDialogueKey = '';
  }

  private clearZoneBanner(): void {
    if (this.zoneBannerHoldTimer !== null) {
      window.clearTimeout(this.zoneBannerHoldTimer);
      this.zoneBannerHoldTimer = null;
    }
    if (this.zoneBannerClearTimer !== null) {
      window.clearTimeout(this.zoneBannerClearTimer);
      this.zoneBannerClearTimer = null;
    }
    this.zoneBannerEl.style.opacity = '0';
    this.zoneBannerEl.style.transform = 'translate(-50%, -56%)';
    this.zoneBannerEl.textContent = '';
  }

  private showZoneBanner(label: string): void {
    if (this.zoneBannerHoldTimer !== null) {
      window.clearTimeout(this.zoneBannerHoldTimer);
      this.zoneBannerHoldTimer = null;
    }
    if (this.zoneBannerClearTimer !== null) {
      window.clearTimeout(this.zoneBannerClearTimer);
      this.zoneBannerClearTimer = null;
    }
    this.zoneBannerEl.textContent = label;
    this.zoneBannerEl.style.transition = 'none';
    this.zoneBannerEl.style.opacity = '0';
    this.zoneBannerEl.style.transform = 'translate(-50%, -44%)';
    void this.zoneBannerEl.offsetWidth;
    this.zoneBannerEl.style.transition = 'opacity 0.38s ease, transform 0.38s ease';
    this.zoneBannerEl.style.opacity = '1';
    this.zoneBannerEl.style.transform = 'translate(-50%, -50%)';

    this.zoneBannerHoldTimer = window.setTimeout(() => {
      this.zoneBannerHoldTimer = null;
      this.zoneBannerEl.style.transition = 'opacity 0.45s ease, transform 0.45s ease';
      this.zoneBannerEl.style.opacity = '0';
      this.zoneBannerEl.style.transform = 'translate(-50%, -56%)';
      this.zoneBannerClearTimer = window.setTimeout(() => {
        this.zoneBannerClearTimer = null;
        this.zoneBannerEl.textContent = '';
      }, 460);
    }, 1450);
  }

  /**
   * Déclenche un fondu visuel temporaire avec message (ex: sieste à l'Auberge « Zzz... Miaou ! »).
   */
  public showTransitionOverlay(message = 'Zzz... Miaou !', durationMs = 1100): void {
    this.clearZoneBanner();
    if (this.manualFadeTimer !== null) {
      window.clearTimeout(this.manualFadeTimer);
      this.manualFadeTimer = null;
    }
    if (this.labelClearTimer !== null) {
      window.clearTimeout(this.labelClearTimer);
      this.labelClearTimer = null;
    }
    this.transitionLabel = message;
    this.transitionTextEl.textContent = message;
    this.manualFadeActive = true;
    this.transitionEl.style.transition = 'opacity 0.28s ease';
    this.transitionEl.style.opacity = '1';
    this.transitionEl.classList.add('is-blocking');

    this.manualFadeTimer = window.setTimeout(() => {
      this.manualFadeTimer = null;
      this.transitionEl.style.opacity = '0';
      this.transitionEl.classList.remove('is-blocking');
      this.labelClearTimer = window.setTimeout(() => {
        this.labelClearTimer = null;
        this.manualFadeActive = false;
        this.transitionEl.style.transition = '';
        this.transitionLabel = '';
        this.transitionTextEl.textContent = '';
      }, 300);
    }, Math.max(400, durationMs));
  }

  /**
   * Intercepte les événements de sieste et de transition de zone pour afficher un texte adapté sur le fondu.
   */
  public handleEvents(events: readonly GameEvent[]): void {
    for (const ev of events) {
      if (ev.type === 'player_rested') {
        this.clearZoneBanner();
        this.showTransitionOverlay('Zzz... Miaou !', 1050);
      } else if (ev.type === 'zone_transition') {
        this.showZoneBanner(getZoneBannerName(ev.zoneId, ev.islandId));
      } else if (ev.type === 'ship_disembarked' && ev.islandId) {
        this.showZoneBanner(getZoneBannerName('overworld', ev.islandId));
      }
    }
  }

  /**
   * Synchronise Écran Titre, Dialogue, Pause, Défaite, Victoire et Fondu avec l'état du jeu.
   */
  public update(state: GameState, dtOverride?: number): void {
    const nowPerf = typeof performance !== 'undefined' ? performance.now() : 0;
    const dt =
      typeof dtOverride === 'number'
        ? Math.max(0, Math.min(0.1, dtOverride))
        : this.lastUpdatePerfMs > 0
          ? Math.max(0, Math.min(0.1, (nowPerf - this.lastUpdatePerfMs) / 1000))
          : 0.016;
    this.lastUpdatePerfMs = nowPerf;

    // 1. Écrans majeurs (Titre / Défaite / Victoire)
    if (state.screen !== this.lastScreen) {
      this.lastScreen = state.screen;
      this.titleEl.classList.toggle('is-hidden', state.screen !== 'title');
      this.defeatEl.classList.toggle('is-hidden', state.screen !== 'defeat');
      this.victoryEl.classList.toggle('is-hidden', state.screen !== 'victory');
      if (
        state.screen === 'title' ||
        state.screen === 'defeat' ||
        state.screen === 'victory'
      ) {
        this.clearZoneBanner();
      }
    }

    // 2. Menu Pause & Options
    const pauseVisible = state.screen === 'paused' || state.activeModal === 'pause';
    if (pauseVisible !== this.lastPauseVisible) {
      this.lastPauseVisible = pauseVisible;
      this.pauseEl.classList.toggle('is-hidden', !pauseVisible);
    }

    const opts = state.options;
    if (opts && (pauseVisible || this.lastOptionsKey === '')) {
      const shakePct = Math.round(Math.max(0, Math.min(1, opts.screenShakeIntensity ?? 1)) * 100);
      const particlePct = Math.round(Math.max(0.5, Math.min(1.5, opts.particleDensity ?? 1)) * 100);
      const gQual = opts.graphicsQuality ?? 'ultra';
      const bloomOn = opts.bloomEnabled !== false;
      const ssaoOn = opts.ssaoEnabled !== false;
      const tiltOn = opts.tiltShiftEnabled !== false;
      const optKey = `${opts.wildlifeDensity}|${shakePct}|${opts.showDamageNumbers ? 1 : 0}|${gQual}|${bloomOn ? 1 : 0}|${ssaoOn ? 1 : 0}|${tiltOn ? 1 : 0}|${particlePct}`;
      if (optKey !== this.lastOptionsKey) {
        this.lastOptionsKey = optKey;
        const shakeStr = String(shakePct);
        if (this.screenShakeInput.value !== shakeStr) {
          this.screenShakeInput.value = shakeStr;
        }
        this.screenShakeValueEl.textContent = `${shakePct} %`;

        for (const opt of WILDLIFE_OPTIONS) {
          const active = opts.wildlifeDensity === opt.value;
          this.wildlifeButtons[opt.value].classList.toggle('is-active', active);
          this.wildlifeButtons[opt.value].setAttribute('aria-pressed', active ? 'true' : 'false');
        }

        const showDmg = opts.showDamageNumbers !== false;
        this.damageNumbersBtn.textContent = showDmg ? 'Activé' : 'Désactivé';
        this.damageNumbersBtn.classList.toggle('is-on', showDmg);
        this.damageNumbersBtn.classList.toggle('is-off', !showDmg);
        this.damageNumbersBtn.setAttribute('aria-pressed', showDmg ? 'true' : 'false');

        for (const opt of GRAPHICS_QUALITY_OPTIONS) {
          const active = gQual === opt.value;
          this.graphicsQualityButtons[opt.value].classList.toggle('is-active', active);
          this.graphicsQualityButtons[opt.value].setAttribute(
            'aria-pressed',
            active ? 'true' : 'false',
          );
        }

        const syncToggle = (btn: HTMLButtonElement, on: boolean): void => {
          btn.textContent = on ? 'Activé' : 'Désactivé';
          btn.classList.toggle('is-on', on);
          btn.classList.toggle('is-off', !on);
          btn.setAttribute('aria-pressed', on ? 'true' : 'false');
        };
        syncToggle(this.bloomToggleBtn, bloomOn);
        syncToggle(this.ssaoToggleBtn, ssaoOn);
        syncToggle(this.tiltShiftToggleBtn, tiltOn);

        const pStr = String(particlePct);
        if (this.particleDensityInput.value !== pStr) {
          this.particleDensityInput.value = pStr;
        }
        this.particleDensityValueEl.textContent = `${particlePct} %`;
      }
    }

    // 3. Stats de l'écran de Victoire
    if (state.screen === 'victory') {
      const vKey = `${Math.floor(state.runStats.playTimeSec)}|${state.player.level}|${state.runStats.enemiesDefeated}|${state.runStats.chestsOpened}`;
      if (vKey !== this.lastVictoryStatsKey) {
        this.lastVictoryStatsKey = vKey;
        this.victoryTimeVal.textContent = formatPlayTime(state.runStats.playTimeSec);
        this.victoryLevelVal.textContent = `Niv. ${state.player.level}`;
        this.victoryEnemiesVal.textContent = String(state.runStats.enemiesDefeated);
        this.victoryChestsVal.textContent = String(state.runStats.chestsOpened);
      }
    }

    // 4. Boîte de Dialogue
    const showDialogue =
      state.screen === 'playing' &&
      state.dialogue.active &&
      state.dialogue.lines.length > 0;
    if (!showDialogue) {
      if (this.lastDialogueKey !== 'hidden') {
        this.lastDialogueKey = 'hidden';
        this.dialogueWrap.classList.add('is-hidden');
        this.dialoguePortraitBox.classList.remove('is-dragon-portrait', 'is-blinking');
        this.dialoguePortraitBox.style.setProperty('--dragon-mouth', '0');
        this.dragonFacial.reset();
      }
    } else {
      const idx = Math.max(
        0,
        Math.min(state.dialogue.lines.length - 1, state.dialogue.currentIndex),
      );
      const line = state.dialogue.lines[idx];
      const dKey = `${idx}|${state.dialogue.lines.length}|${line.speaker}|${line.portraitId}|${line.text}`;
      if (dKey !== this.lastDialogueKey) {
        this.lastDialogueKey = dKey;
        this.dialogueWrap.classList.remove('is-hidden');
        this.dialoguePortraitImg.src =
          this.portraits[line.portraitId] ?? DEFAULT_PORTRAITS.miaou_sprit;
        this.dialogueSpeaker.textContent = line.speaker;
        this.dialogueProgress.textContent = `${idx + 1} / ${state.dialogue.lines.length}`;
        this.dialogueText.textContent = line.text;
        if (line.portraitId !== 'boss_dragon_claw') {
          this.dragonFacial.reset();
        }
      }

      const isDragon = line.portraitId === 'boss_dragon_claw';
      this.dialoguePortraitBox.classList.toggle('is-dragon-portrait', isDragon);
      if (isDragon) {
        const facial = this.dragonFacial.step(dt, true);
        this.dialoguePortraitBox.classList.toggle('is-blinking', facial.blinking);
        this.dialoguePortraitBox.style.setProperty(
          '--dragon-mouth',
          facial.mouthOpen.toFixed(3),
        );
      } else {
        this.dialoguePortraitBox.classList.remove('is-blinking');
      }
    }

    // 5. Fondu de transition piloté par GameState.transitionFade
    if (!this.manualFadeActive) {
      const fade = Math.max(0, Math.min(1, state.transitionFade));
      const quantized = Math.round(fade * 100) / 100;
      if (quantized !== this.lastFadeValue) {
        this.lastFadeValue = quantized;
        this.transitionEl.style.opacity = quantized > 0.005 ? String(quantized) : '0';
        this.transitionEl.classList.toggle('is-blocking', quantized > 0.15);
        if (quantized <= 0.01 && this.transitionLabel && this.labelClearTimer === null) {
          this.transitionLabel = '';
          this.transitionTextEl.textContent = '';
        }
      }
    }
  }

  public dispose(): void {
    if (typeof window !== 'undefined') {
      window.removeEventListener('keydown', this.onTitleKeyDown);
    }
    this.clearZoneBanner();
    if (this.manualFadeTimer !== null) {
      window.clearTimeout(this.manualFadeTimer);
      this.manualFadeTimer = null;
    }
    if (this.labelClearTimer !== null) {
      window.clearTimeout(this.labelClearTimer);
      this.labelClearTimer = null;
    }
    this.rootEl.remove();
  }

  private createVictoryStatBox(
    parent: HTMLElement,
    label: string,
    initialValue: string,
  ): HTMLSpanElement {
    const box = document.createElement('div');
    box.className = 'victory-stat-box';
    const lbl = document.createElement('span');
    lbl.className = 'victory-stat-label';
    lbl.textContent = label;
    const val = document.createElement('span');
    val.className = 'victory-stat-val';
    val.textContent = initialValue;
    box.append(lbl, val);
    parent.appendChild(box);
    return val;
  }
}
