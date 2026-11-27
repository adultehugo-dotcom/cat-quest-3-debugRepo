import {
  AUDIO_PREFS_STORAGE_KEY,
  type AudioPrefs,
  type GameEvent,
  type MusicTrackId,
  type SfxId,
  type SpellId,
  type StorageAdapter,
} from '../game/types';
import { resolveAssetUrl } from '../art/hdAssets';
import { LocalMusicPlayer } from './localMusic';
import { playProceduralSfx } from './sfxSynth';
import {
  WeatherAudioController,
  type WeatherAudioState,
  type WeatherAudioStatus,
} from './weatherAudio';

export type { WeatherAudioState, WeatherAudioStatus } from './weatherAudio';

const DEFAULT_VOLUME = 0.85;
const DEFAULT_SFX_BUS_GAIN = 0.82;
const DEFAULT_BGM_BUS_GAIN = 0.2;
const DEFAULT_WEATHER_BUS_GAIN = 0.4;

// Correspondance entre SfxId et fichiers audio locaux enregistrés (public/assets/audio/sfx/)
export const LOCAL_SFX_FILES: Readonly<Record<SfxId, string>> = {
  sword_swing: 'assets/audio/sfx/swing_wood.ogg',
  swing_wood: 'assets/audio/sfx/swing_wood.ogg',
  swing_steel: 'assets/audio/sfx/swing_steel.ogg',
  swing_staff: 'assets/audio/sfx/swing_staff.ogg',
  swing_dragon: 'assets/audio/sfx/swing_dragon.ogg',
  sword_hit: 'assets/audio/sfx/hit_impact.ogg',
  crit_hit: 'assets/audio/sfx/hit_crit.ogg',
  enemy_hurt: 'assets/audio/sfx/enemy_hurt.ogg',
  dodge_whoosh: 'assets/audio/sfx/dodge_whoosh.ogg',
  spell_fire: 'assets/audio/sfx/spell_flamepurr.ogg',
  spell_lightning: 'assets/audio/sfx/spell_lightnyan.ogg',
  spell_ice: 'assets/audio/sfx/spell_freezepaw.ogg',
  spell_heal: 'assets/audio/sfx/spell_healing_paw.ogg',
  spell_flamepurr: 'assets/audio/sfx/spell_flamepurr.ogg',
  spell_lightnyan: 'assets/audio/sfx/spell_lightnyan.ogg',
  spell_freezepaw: 'assets/audio/sfx/spell_freezepaw.ogg',
  spell_healing_paw: 'assets/audio/sfx/spell_healing_paw.ogg',
  spell_aegis_purr: 'assets/audio/sfx/spell_aegis_purr.ogg',
  spell_pounce_dash: 'assets/audio/sfx/spell_pounce_dash.ogg',
  spell_meteor_paw: 'assets/audio/sfx/spell_meteor_paw.ogg',
  spell_meteor_fall: 'assets/audio/sfx/spell_meteor_fall.ogg',
  player_hurt: 'assets/audio/sfx/hero_hurt.ogg',
  chest_creak: 'assets/audio/sfx/chest_creak.ogg',
  chest_open: 'assets/audio/sfx/chest_open.ogg',
  level_up: 'assets/audio/sfx/level_up.ogg',
  coin_pickup: 'assets/audio/sfx/coin_pickup.ogg',
  menu_open: 'assets/audio/sfx/menu_open.ogg',
  menu_close: 'assets/audio/sfx/menu_close.ogg',
  map_open: 'assets/audio/sfx/map_open.ogg',
  npc_talk: 'assets/audio/sfx/npc_talk.ogg',
  interact: 'assets/audio/sfx/interact.ogg',
  special_interact: 'assets/audio/sfx/special_interact.ogg',
  meow_ui: 'assets/audio/sfx/meow_ui.ogg',
  boss_roar: 'assets/audio/sfx/boss_roar.ogg',
  boss_dragon_flame: 'assets/audio/sfx/boss_dragon_flame.ogg',
  boss_dragon_slam: 'assets/audio/sfx/boss_dragon_slam.ogg',
  boss_rat_attack: 'assets/audio/sfx/boss_rat_attack.ogg',
  hero_death: 'assets/audio/sfx/hero_death.ogg',
};

const SFX_GAIN_SCALE: Partial<Record<SfxId, number>> = {
  swing_wood: 0.72,
  swing_steel: 0.78,
  swing_staff: 0.74,
  swing_dragon: 0.88,
  sword_swing: 0.72,
  sword_hit: 0.82,
  crit_hit: 0.88,
  enemy_hurt: 0.45,
  player_hurt: 0.86,
  dodge_whoosh: 0.68,
  coin_pickup: 0.66,
  menu_open: 0.65,
  menu_close: 0.62,
  map_open: 0.78,
  npc_talk: 0.72,
  interact: 0.58,
  special_interact: 0.76,
  meow_ui: 0.55,
  chest_creak: 0.84,
  chest_open: 0.88,
  level_up: 0.9,
  spell_meteor_fall: 0.66,
  boss_roar: 0.92,
  boss_dragon_flame: 0.84,
  boss_dragon_slam: 0.9,
  boss_rat_attack: 0.82,
  hero_death: 0.92,
};

// Délai minimal (ms) par SFX pour éviter le stacking agressif sur coups multiples simultanés
const SFX_MIN_INTERVAL_MS: Partial<Record<SfxId, number>> = {
  sword_hit: 35,
  crit_hit: 40,
  enemy_hurt: 75,
  coin_pickup: 45,
  player_hurt: 120,
  spell_meteor_fall: 90,
  boss_dragon_flame: 160,
  boss_dragon_slam: 160,
  boss_rat_attack: 160,
};

function getBrowserStorage(): StorageAdapter | null {
  try {
    if (typeof window !== 'undefined' && window.localStorage) {
      return window.localStorage;
    }
  } catch {
    // Mode privé ou stockage indisponible
  }
  return null;
}

function clamp01(value: number): number {
  if (!Number.isFinite(value)) return DEFAULT_VOLUME;
  return Math.max(0, Math.min(1, value));
}

function getAudioContextCtor(): (new () => AudioContext) | null {
  if (typeof window === 'undefined') return null;
  const win = globalThis as typeof globalThis & {
    webkitAudioContext?: new () => AudioContext;
  };
  return win.AudioContext ?? win.webkitAudioContext ?? null;
}

export function mapSpellToSfx(spellId: SpellId | undefined): SfxId | null {
  switch (spellId) {
    case 'flamepurr':
      return 'spell_flamepurr';
    case 'lightnyan':
      return 'spell_lightnyan';
    case 'freezepaw':
      return 'spell_freezepaw';
    case 'healing_paw':
      return 'spell_healing_paw';
    case 'aegis_purr':
      return 'spell_aegis_purr';
    case 'pounce_dash':
      return 'spell_pounce_dash';
    case 'meteor_paw':
      return 'spell_meteor_paw';
    default:
      return null;
  }
}

export function mapWeaponToSwingSfx(weaponId: string | undefined): SfxId {
  switch (weaponId) {
    case 'sword_steel':
      return 'swing_steel';
    case 'staff_arcane':
      return 'swing_staff';
    case 'blade_dragon':
      return 'swing_dragon';
    case 'sword_wood':
    default:
      return 'swing_wood';
  }
}

/**
 * Moteur audio (Web Audio API) :
 * - Création / reprise automatique de l'AudioContext sur 1re interaction utilisateur
 * - Hiérarchie masterGain / sfxGain / bgmGain / weatherGain + compresseur anti-saturation
 * - Préchargement asynchrone des SFX enregistrés locaux (public/assets/audio/sfx/*.ogg) avec repli Web Audio
 * - 6 pistes musicales locales (menu, overworld, maritime, dungeon, combat, boss) avec crossfade doux
 * - Ambiances météo & maritimes locales (mer, vent, pluie, oiseaux de beau temps, tonnerre)
 */
export class AudioEngine {
  private readonly storage: StorageAdapter | null;
  private ctx: AudioContext | null = null;
  private masterGain: GainNode | null = null;
  private sfxGain: GainNode | null = null;
  private bgmGain: GainNode | null = null;
  private weatherGain: GainNode | null = null;
  private compressor: DynamicsCompressorNode | null = null;
  private musicPlayer: LocalMusicPlayer | null = null;
  private weatherAudio: WeatherAudioController | null = null;
  private readonly sfxBuffers = new Map<string, AudioBuffer>();
  private sfxPreloadStarted = false;

  private prefs: AudioPrefs;
  private desiredTheme: MusicTrackId | null = null;
  private lastWeatherState: WeatherAudioState | null = null;
  private lastSfxTimestamp: Partial<Record<SfxId, number>> = {};
  private unlockListenersBound = false;
  private disposed = false;

  private readonly onFirstGesture = (): void => {
    this.unlock();
  };

  constructor(storage?: StorageAdapter) {
    this.storage = storage ?? getBrowserStorage();
    this.prefs = this.loadPrefs();
    this.bindUnlockListeners();
  }

  public isUnlocked(): boolean {
    return this.ctx !== null && this.ctx.state === 'running';
  }

  public isMuted(): boolean {
    return this.prefs.muted;
  }

  public getVolume(): number {
    return this.prefs.volume;
  }

  public getPrefs(): AudioPrefs {
    return { ...this.prefs };
  }

  public getMusicTheme(): MusicTrackId | null {
    return this.desiredTheme;
  }

  public getLoadedSfxCount(): number {
    return this.sfxBuffers.size;
  }

  /**
   * Initialise ou reprend l'AudioContext (appelé automatiquement sur 1re interaction).
   */
  public unlock(): void {
    if (this.disposed) return;

    if (!this.ctx) {
      const Ctor = getAudioContextCtor();
      if (!Ctor) return;

      try {
        const ctx = new Ctor();
        const masterGain = ctx.createGain();
        const sfxGain = ctx.createGain();
        const bgmGain = ctx.createGain();
        const weatherGain = ctx.createGain();
        const compressor = ctx.createDynamicsCompressor();

        compressor.threshold.setValueAtTime(-12, ctx.currentTime);
        compressor.knee.setValueAtTime(16, ctx.currentTime);
        compressor.ratio.setValueAtTime(4, ctx.currentTime);
        compressor.attack.setValueAtTime(0.005, ctx.currentTime);
        compressor.release.setValueAtTime(0.15, ctx.currentTime);

        sfxGain.gain.setValueAtTime(DEFAULT_SFX_BUS_GAIN, ctx.currentTime);
        bgmGain.gain.setValueAtTime(DEFAULT_BGM_BUS_GAIN, ctx.currentTime);
        weatherGain.gain.setValueAtTime(DEFAULT_WEATHER_BUS_GAIN, ctx.currentTime);

        sfxGain.connect(masterGain);
        bgmGain.connect(masterGain);
        weatherGain.connect(masterGain);
        masterGain.connect(compressor);
        compressor.connect(ctx.destination);

        this.ctx = ctx;
        this.masterGain = masterGain;
        this.sfxGain = sfxGain;
        this.bgmGain = bgmGain;
        this.weatherGain = weatherGain;
        this.compressor = compressor;
        this.musicPlayer = new LocalMusicPlayer(ctx, bgmGain);
        this.weatherAudio = new WeatherAudioController(ctx, weatherGain);
        this.weatherAudio.startLoading();
        this.preloadLocalSfx();

        this.applyMasterGain(true);
      } catch {
        return;
      }
    }

    if (this.ctx && this.ctx.state === 'suspended') {
      void this.ctx
        .resume()
        .then(() => {
          this.onContextRunning();
        })
        .catch(() => {
          // Le navigateur peut refuser hors geste direct ; on retentera au prochain geste
        });
    } else if (this.ctx && this.ctx.state === 'running') {
      this.onContextRunning();
    }
  }

  /**
   * Bascule l'état muet et persiste dans localStorage. Retourne le nouvel état muted.
   */
  public toggleMute(): boolean {
    this.unlock();
    this.prefs.muted = !this.prefs.muted;
    this.applyMasterGain(false);
    this.savePrefs();
    return this.prefs.muted;
  }

  public setMuted(muted: boolean): void {
    this.prefs.muted = muted;
    this.applyMasterGain(false);
    this.savePrefs();
  }

  /**
   * Définit le volume global (0..1) et persiste dans localStorage.
   */
  public setVolume(volume: number): void {
    this.prefs.volume = clamp01(volume);
    if (this.prefs.volume > 0 && this.prefs.muted) {
      this.prefs.muted = false;
    }
    this.applyMasterGain(false);
    this.savePrefs();
  }

  /**
   * Joue un effet sonore (fichier audio local enregistré si décodé, sinon repli Web Audio).
   */
  public playSfx(name: SfxId): void {
    if (this.disposed || this.prefs.muted || this.prefs.volume <= 0.001) {
      return;
    }
    if (!this.ctx || !this.sfxGain || this.ctx.state !== 'running') {
      return;
    }

    const minInterval = SFX_MIN_INTERVAL_MS[name] ?? 0;
    if (minInterval > 0) {
      const nowMs = performance.now();
      const prevMs = this.lastSfxTimestamp[name] ?? 0;
      if (nowMs - prevMs < minInterval) {
        return;
      }
      this.lastSfxTimestamp[name] = nowMs;
    }

    const assetPath = LOCAL_SFX_FILES[name];
    const buffer = assetPath ? this.sfxBuffers.get(assetPath) : undefined;
    if (buffer) {
      this.playBufferedSfx(buffer, name);
      return;
    }

    playProceduralSfx(this.ctx, this.sfxGain, name);
  }

  /**
   * Définit le thème musical actif ('menu' | 'overworld' | 'maritime' | 'dungeon' | 'combat' | 'boss' | null)
   * avec crossfade doux.
   */
  public setMusicTheme(theme: MusicTrackId | null, fadeSeconds = 1.0): void {
    if (this.disposed) return;
    this.desiredTheme = theme;
    if (this.musicPlayer && this.ctx && this.ctx.state === 'running') {
      this.musicPlayer.setTheme(theme, fadeSeconds);
    }
  }

  /**
   * Met à jour les ambiances météo & maritimes (mer, vent, pluie, oiseaux) avec transitions lissées.
   */
  public updateWeatherAmbience(state: WeatherAudioState, dt: number): void {
    if (this.disposed) return;
    this.lastWeatherState = { ...state };
    if (this.weatherAudio && this.ctx && this.ctx.state === 'running') {
      this.weatherAudio.update(state, dt);
    }
  }

  /**
   * Déclenche un coup de tonnerre one-shot (respecte muted, volume, inOverworld et ctx running).
   */
  public triggerThunder(intensity = 1.0): void {
    if (this.disposed || this.prefs.muted || this.prefs.volume <= 0.001) {
      return;
    }
    if (!this.ctx || !this.weatherAudio || this.ctx.state !== 'running') {
      return;
    }
    if (this.lastWeatherState && !this.lastWeatherState.inOverworld) {
      return;
    }
    this.weatherAudio.triggerThunder(intensity);
  }

  /**
   * Retourne l'état courant des pistes météo chargées, en repli, gains actifs et compteur tonnerre.
   */
  public getWeatherAudioStatus(): WeatherAudioStatus {
    if (!this.weatherAudio) {
      return {
        loadedTracks: [],
        fallbackTracks: [],
        activeGains: { ocean: 0, wind: 0, rain: 0, birds: 0 },
        thunderCount: 0,
      };
    }
    return this.weatherAudio.getStatus();
  }

  /**
   * Traduit un lot d'événements de simulation en effets sonores adaptés.
   */
  public handleEvents(events: readonly GameEvent[]): void {
    if (this.disposed || events.length === 0) return;

    let playedChest = false;
    let playedLevelUp = false;
    let playedNpc = false;
    let playedSpecial = false;

    for (const ev of events) {
      switch (ev.type) {
        case 'melee_swing':
          this.playSfx(mapWeaponToSwingSfx(ev.weaponId));
          break;
        case 'hit_enemy':
          this.playSfx(ev.isCrit ? 'crit_hit' : 'sword_hit');
          this.playSfx('enemy_hurt');
          break;
        case 'hit_player':
          this.playSfx('player_hurt');
          break;
        case 'enemy_died':
          this.playSfx('coin_pickup');
          break;
        case 'spell_cast': {
          const sfx = mapSpellToSfx(ev.spellId);
          if (sfx) this.playSfx(sfx);
          break;
        }
        case 'starfall_impact':
          this.playSfx('spell_meteor_fall');
          break;
        case 'dodge_roll':
          this.playSfx('dodge_whoosh');
          break;
        case 'level_up':
          if (!playedLevelUp) {
            this.playSfx('level_up');
            playedLevelUp = true;
          }
          break;
        case 'chest_opening_start':
          this.playSfx('chest_creak');
          break;
        case 'chest_opened':
          if (!playedChest) {
            this.playSfx('chest_open');
            playedChest = true;
          }
          break;
        case 'item_upgraded':
          if (!playedSpecial) {
            this.playSfx('special_interact');
            playedSpecial = true;
          }
          break;
        case 'quest_updated':
          if (!playedSpecial) {
            this.playSfx('special_interact');
            playedSpecial = true;
          }
          break;
        case 'quest_completed':
          if (!playedLevelUp) {
            this.playSfx('level_up');
            playedLevelUp = true;
          }
          break;
        case 'player_rested':
          if (!playedSpecial) {
            this.playSfx('special_interact');
            playedSpecial = true;
          }
          break;
        case 'dialogue_started':
          if (!playedNpc) {
            this.playSfx('npc_talk');
            playedNpc = true;
          }
          break;
        case 'portal_enter':
          if (!playedSpecial) {
            this.playSfx('special_interact');
            playedSpecial = true;
          }
          break;
        case 'boss_phase_two':
          this.playSfx('boss_roar');
          break;
        case 'boss_attack_sfx':
          if (ev.sfxId) {
            this.playSfx(ev.sfxId);
          }
          break;
        case 'telegraph_impact':
          if (ev.enemyTypeId === 'boss_dragon_claw') {
            this.playSfx(
              ev.shape === 'cone' || ev.patternId?.includes('flame')
                ? 'boss_dragon_flame'
                : 'boss_dragon_slam',
            );
          } else if (ev.enemyTypeId === 'boss_rat_king') {
            this.playSfx('boss_rat_attack');
          }
          break;
        case 'hero_death_start':
        case 'player_died':
          this.playSfx('hero_death');
          break;
        case 'victory':
          if (!playedLevelUp) {
            this.playSfx('level_up');
            playedLevelUp = true;
          }
          break;
        case 'ship_boarding':
        case 'ship_disembarked':
          if (!playedSpecial) {
            this.playSfx('interact');
            playedSpecial = true;
          }
          break;
        case 'zone_transition':
        case 'portal_exit':
        case 'heal_tick':
        case 'mp_gain':
        case 'toast':
        case 'ship_boarded':
        case 'ship_docking':
        case 'ship_refused':
          break;
      }
    }
  }

  public dispose(): void {
    this.disposed = true;
    this.unbindUnlockListeners();
    if (this.musicPlayer) {
      this.musicPlayer.dispose();
      this.musicPlayer = null;
    }
    if (this.weatherAudio) {
      this.weatherAudio.dispose();
      this.weatherAudio = null;
    }
    this.sfxBuffers.clear();
    this.lastWeatherState = null;
    for (const node of [
      this.sfxGain,
      this.bgmGain,
      this.weatherGain,
      this.masterGain,
      this.compressor,
    ]) {
      if (node) {
        try {
          node.disconnect();
        } catch {
          // Ignore
        }
      }
    }
    this.masterGain = null;
    this.sfxGain = null;
    this.bgmGain = null;
    this.weatherGain = null;
    this.compressor = null;
    if (this.ctx) {
      void this.ctx.close().catch(() => {
        // Ignore
      });
      this.ctx = null;
    }
  }

  private preloadLocalSfx(): void {
    if (this.disposed || this.sfxPreloadStarted || !this.ctx || typeof fetch !== 'function') {
      return;
    }
    this.sfxPreloadStarted = true;
    const uniqueFiles = Array.from(new Set(Object.values(LOCAL_SFX_FILES)));
    // Préchargement en petits lots asynchrones pour éviter tout micro-freeze au démarrage
    const ctx = this.ctx;
    void (async () => {
      const BATCH_SIZE = 6;
      for (let i = 0; i < uniqueFiles.length; i += BATCH_SIZE) {
        if (this.disposed) return;
        const batch = uniqueFiles.slice(i, i + BATCH_SIZE);
        await Promise.all(
          batch.map(async (relPath) => {
            try {
              const res = await fetch(resolveAssetUrl(relPath));
              if (!res.ok || this.disposed) return;
              const arr = await res.arrayBuffer();
              if (this.disposed || arr.byteLength < 64) return;
              const decoded = await new Promise<AudioBuffer | null>((resolve) => {
                try {
                  const p = ctx.decodeAudioData(
                    arr.slice(0),
                    (b) => resolve(b),
                    () => resolve(null),
                  );
                  if (p && typeof p.then === 'function') {
                    p.then(
                      (b) => resolve(b),
                      () => resolve(null),
                    );
                  }
                } catch {
                  resolve(null);
                }
              });
              if (decoded && !this.disposed) {
                this.sfxBuffers.set(relPath, decoded);
              }
            } catch {
              // Fallback Web Audio conservé proprement
            }
          }),
        );
      }
    })();
  }

  private playBufferedSfx(buffer: AudioBuffer, name: SfxId): void {
    if (!this.ctx || !this.sfxGain) return;
    try {
      const src = this.ctx.createBufferSource();
      src.buffer = buffer;
      // Légère variation de pitch sur les coups / pas / impacts pour un rendu organique
      const pitchJitter =
        name.startsWith('swing_') ||
        name === 'sword_hit' ||
        name === 'enemy_hurt' ||
        name === 'spell_meteor_fall'
          ? 0.94 + Math.random() * 0.12
          : 1.0;
      src.playbackRate.setValueAtTime(pitchJitter, this.ctx.currentTime);

      const gain = this.ctx.createGain();
      gain.gain.setValueAtTime(SFX_GAIN_SCALE[name] ?? 0.82, this.ctx.currentTime);

      src.connect(gain);
      gain.connect(this.sfxGain);
      src.onended = () => {
        try {
          src.disconnect();
          gain.disconnect();
        } catch {
          // Ignore
        }
      };
      src.start(this.ctx.currentTime);
    } catch {
      playProceduralSfx(this.ctx, this.sfxGain, name);
    }
  }

  private onContextRunning(): void {
    this.unbindUnlockListeners();
    this.applyMasterGain(false);
    if (this.musicPlayer && this.desiredTheme !== null) {
      this.musicPlayer.setTheme(this.desiredTheme, 0.9);
    }
    if (this.weatherAudio) {
      if (this.lastWeatherState) {
        this.weatherAudio.update(this.lastWeatherState, 0.016);
      } else {
        this.weatherAudio.syncCurrentState();
      }
    }
  }

  private applyMasterGain(immediate: boolean): void {
    if (!this.ctx || !this.masterGain) return;
    const now = this.ctx.currentTime;
    const target = this.prefs.muted ? 0 : this.prefs.volume;
    const gainParam = this.masterGain.gain;
    gainParam.cancelScheduledValues(now);
    if (immediate) {
      gainParam.setValueAtTime(target, now);
    } else {
      gainParam.setValueAtTime(gainParam.value, now);
      gainParam.linearRampToValueAtTime(target, now + 0.04);
    }
  }

  private bindUnlockListeners(): void {
    if (this.unlockListenersBound || typeof window === 'undefined') return;
    this.unlockListenersBound = true;
    window.addEventListener('pointerdown', this.onFirstGesture, { passive: true });
    window.addEventListener('keydown', this.onFirstGesture, { passive: true });
  }

  private unbindUnlockListeners(): void {
    if (!this.unlockListenersBound || typeof window === 'undefined') return;
    this.unlockListenersBound = false;
    window.removeEventListener('pointerdown', this.onFirstGesture);
    window.removeEventListener('keydown', this.onFirstGesture);
  }

  private loadPrefs(): AudioPrefs {
    const fallback: AudioPrefs = { muted: false, volume: DEFAULT_VOLUME };
    if (!this.storage) return fallback;
    try {
      const raw = this.storage.getItem(AUDIO_PREFS_STORAGE_KEY);
      if (!raw) return fallback;
      const parsed: unknown = JSON.parse(raw);
      if (typeof parsed !== 'object' || parsed === null) return fallback;
      const obj = parsed as Partial<AudioPrefs>;
      return {
        muted: typeof obj.muted === 'boolean' ? obj.muted : false,
        volume: typeof obj.volume === 'number' ? clamp01(obj.volume) : DEFAULT_VOLUME,
      };
    } catch {
      return fallback;
    }
  }

  private savePrefs(): void {
    if (!this.storage) return;
    try {
      this.storage.setItem(AUDIO_PREFS_STORAGE_KEY, JSON.stringify(this.prefs));
    } catch {
      // Stockage plein ou bloqué
    }
  }
}
