import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AudioEngine } from '../src/audio/audioEngine';
import {
  BESTIARY_ENTRIES,
  BESTIARY_ORDER,
  STATUS_DISPLAY_LABELS,
} from '../src/data/bestiaryData';
import { ENEMIES } from '../src/data/enemiesData';
import {
  EQUIPMENT,
  WEAPON_FAMILY_LABELS,
} from '../src/data/equipmentData';
import { GameEngine } from '../src/game/gameEngine';
import {
  addEquipment,
  computeEquipmentComparison,
  getEquipmentUpgradeCost,
  getForgeUpgradePreview,
  isMaxUpgrade,
  upgradeEquipment,
} from '../src/game/progression';
import {
  DEFAULT_GAME_OPTIONS,
  createInitialBestiaryState,
  loadGameOptions,
  normalizeBestiaryState,
  saveGameOptions,
  serializeGameState,
  validateSaveData,
} from '../src/game/saveSystem';
import {
  applyStatusEffect,
  hasStatus,
  purgeEntityStatuses,
  reduceBurnOnDodge,
} from '../src/game/statusEffects';
import {
  AUDIO_PREFS_STORAGE_KEY,
  GAME_OPTIONS_STORAGE_KEY,
  MAX_FORGE_UPGRADE_LEVEL,
  SAVE_STORAGE_KEY,
  type EnemyTypeId,
  type GameEvent,
  type StatusEffectId,
  type WeaponFamily,
} from '../src/game/types';

class MemoryStorage implements Storage {
  private readonly store = new Map<string, string>();
  public get length(): number {
    return this.store.size;
  }
  public clear(): void {
    this.store.clear();
  }
  public getItem(key: string): string | null {
    return this.store.has(key) ? (this.store.get(key) ?? null) : null;
  }
  public key(index: number): string | null {
    return Array.from(this.store.keys())[index] ?? null;
  }
  public removeItem(key: string): void {
    this.store.delete(key);
  }
  public setItem(key: string, value: string): void {
    this.store.set(key, String(value));
  }
}

const ALL_WEAPON_FAMILIES = Object.keys(WEAPON_FAMILY_LABELS) as WeaponFamily[];

describe('Phase 6 — Studio UI, Forge +3, Comparateur, Options, Bestiaire & Persistance', () => {
  let storage: MemoryStorage;
  let prevWindow: unknown;

  beforeEach(() => {
    storage = new MemoryStorage();
    prevWindow = (globalThis as Record<string, unknown>).window;
    Object.defineProperty(globalThis, 'localStorage', {
      value: storage,
      configurable: true,
      writable: true,
    });
    Object.defineProperty(globalThis, 'window', {
      value: {
        localStorage: storage,
        addEventListener: () => {},
        removeEventListener: () => {},
      },
      configurable: true,
      writable: true,
    });
  });

  afterEach(() => {
    Object.defineProperty(globalThis, 'window', {
      value: prevWindow,
      configurable: true,
      writable: true,
    });
  });

  it('Catalogue Bestiaire complet (17 créatures, portraits relatifs ./assets/, 0 chemin absolu)', () => {
    expect(BESTIARY_ORDER).toHaveLength(17);
    const expectedIds: EnemyTypeId[] = [
      'slime_yarn',
      'mouse_goblin',
      'thorn_wolf',
      'fishbone_skeleton',
      'frost_golem',
      'boss_rat_king',
      'boss_dragon_claw',
    ];
    for (const id of expectedIds) {
      const meta = BESTIARY_ENTRIES[id];
      const def = ENEMIES[id];
      expect(meta).toBeDefined();
      expect(def).toBeDefined();
      expect(meta.portraitPath).toBe(`./assets/characters/${id}.png`);
      expect(meta.portraitPath.startsWith('/assets/')).toBe(false);
      expect(meta.skills.length).toBeGreaterThanOrEqual(2);
      expect(meta.zoneLabel.length).toBeGreaterThan(2);
      expect(meta.lockedZoneHint.length).toBeGreaterThan(2);
    }

    const allStatuses: StatusEffectId[] = [
      'burn',
      'chill',
      'poison',
      'bleed',
      'stun',
      'shock',
      'curse',
    ];
    for (const st of allStatuses) {
      expect(STATUS_DISPLAY_LABELS[st].length).toBeGreaterThan(2);
    }
  });

  it('Migration rétrocompatible des sauvegardes legacy (gloves/boots/trinket ignorés, boss bestiaire rétroactif, options par défaut)', () => {
    const baseEngine = new GameEngine({ storage });
    baseEngine.startNewGame();
    const baseSnap = serializeGameState(baseEngine.state);

    const legacySave = {
      ...baseSnap,
      version: 1,
      player: {
        ...baseSnap.player,
        equipped: {
          weapon: 'blade_dragon',
          shield: 'shield_wood',
          helmet: 'helm_bandana',
          armor: 'armor_tunic',
          cape: 'cape_traveler',
          gloves: 'gloves_leather',
          boots: 'boots_traveler',
          trinket: 'trinket_charm',
        },
        inventory: {
          ...baseSnap.player.inventory,
          blade_dragon: { id: 'blade_dragon', level: 2, upgradeLevel: 3 },
          gloves_leather: { id: 'gloves_leather', level: 1, upgradeLevel: 0 },
          boots_traveler: { id: 'boots_traveler', level: 1, upgradeLevel: 0 },
          trinket_charm: { id: 'trinket_charm', level: 1, upgradeLevel: 0 },
        },
      },
      defeatedBossIds: ['boss_rat_king'],
    } as Record<string, unknown>;
    delete legacySave.options;
    delete legacySave.bestiary;

    const validated = validateSaveData(legacySave);
    expect(validated).not.toBeNull();
    if (!validated) return;

    // Slots obsolètes purgés proprement
    expect(Object.keys(validated.player.equipped).sort()).toEqual([
      'armor',
      'cape',
      'helmet',
      'shield',
      'weapon',
    ]);
    expect(validated.player.inventory['gloves_leather']).toBeUndefined();
    expect(validated.player.inventory['trinket_charm']).toBeUndefined();
    expect(validated.player.inventory['blade_dragon']?.upgradeLevel).toBe(3);

    // Sur une sauvegarde legacy sans bestiary/options, validateSaveData laisse undefined,
    // puis continueSavedGame() migre automatiquement vers les défauts & débloque les boss vaincus
    expect(validated.bestiary).toBeUndefined();
    expect(validated.options).toBeUndefined();
    storage.setItem(SAVE_STORAGE_KEY, JSON.stringify(legacySave));
    const resumed = new GameEngine({ storage });
    expect(resumed.continueSavedGame()).toBe(true);
    expect(resumed.state.options).toEqual(DEFAULT_GAME_OPTIONS);
    expect(resumed.state.bestiary.boss_rat_king.unlocked).toBe(true);
    expect(resumed.state.bestiary.boss_rat_king.defeatedCount).toBeGreaterThanOrEqual(1);
    expect(resumed.state.bestiary.boss_dragon_claw.unlocked).toBe(false);
    expect(resumed.state.bestiary.slime_yarn.unlocked).toBe(false);
  });

  it('Persistance round-trip complète : bestiaire + options + équipement +3', () => {
    const engine = new GameEngine({ storage });
    engine.startNewGame();
    engine.state.player.gold = 2500;
    addEquipment(engine.state.player, 'dagger_viper');
    engine.equipItem('dagger_viper');

    // Forge jusqu'à +3
    expect(engine.upgradeEquipment('dagger_viper').success).toBe(true);
    expect(engine.upgradeEquipment('dagger_viper').success).toBe(true);
    expect(engine.upgradeEquipment('dagger_viper').success).toBe(true);
    expect(engine.state.player.inventory['dagger_viper']?.upgradeLevel).toBe(3);

    // Options gameplay personnalisées
    engine.setScreenShakeIntensity(0.4);
    engine.setWildlifeDensity('low');
    engine.setShowDamageNumbers(false);

    // Bestiaire peuplé
    engine.state.bestiary.slime_yarn = { defeatedCount: 5, unlocked: true };
    engine.state.bestiary.boss_dragon_claw = { defeatedCount: 1, unlocked: true };
    expect(engine.saveCurrentGame()).toBe(true);

    // Vérification sérialisation directe
    const serialized = serializeGameState(engine.state);
    const revalidated = validateSaveData(serialized);
    expect(revalidated).not.toBeNull();
    expect(revalidated?.options).toMatchObject({
      wildlifeDensity: 'low',
      screenShakeIntensity: 0.4,
      showDamageNumbers: false,
    });
    expect(revalidated?.bestiary?.slime_yarn).toEqual({ defeatedCount: 5, unlocked: true });
    expect(revalidated?.bestiary?.boss_dragon_claw).toEqual({ defeatedCount: 1, unlocked: true });

    // Rechargement complet via un nouveau GameEngine (simule page.reload + Continuer)
    const reloaded = new GameEngine({ storage });
    expect(reloaded.hasSavedGame()).toBe(true);
    expect(reloaded.continueSavedGame()).toBe(true);
    expect(reloaded.state.player.equipped.weapon).toBe('dagger_viper');
    expect(reloaded.state.player.inventory['dagger_viper']?.upgradeLevel).toBe(3);
    expect(reloaded.state.options).toMatchObject({
      wildlifeDensity: 'low',
      screenShakeIntensity: 0.4,
      showDamageNumbers: false,
    });
    expect(reloaded.state.bestiary.slime_yarn).toEqual({ defeatedCount: 5, unlocked: true });
    expect(reloaded.state.bestiary.boss_dragon_claw).toEqual({ defeatedCount: 1, unlocked: true });
  });

  it('6 familles d’armes, comparateur signé & Forge +1 → +3 avec événement forge_upgraded', () => {
    expect(ALL_WEAPON_FAMILIES).toHaveLength(6);
    const presentFamilies = new Set<WeaponFamily>();
    for (const def of Object.values(EQUIPMENT)) {
      if (def.slot === 'weapon' && def.weaponFamily) {
        presentFamilies.add(def.weaponFamily);
      }
    }
    for (const family of ALL_WEAPON_FAMILIES) {
      expect(presentFamilies.has(family)).toBe(true);
    }

    const engine = new GameEngine({ storage });
    engine.startNewGame();
    engine.state.player.gold = 3000;
    addEquipment(engine.state.player, 'dagger_viper');
    addEquipment(engine.state.player, 'halberd_royal');

    // Comparaison d'une arme candidate vs épée en bois équipée
    const cmp = computeEquipmentComparison(engine.state.player, 'dagger_viper');
    expect(cmp).not.toBeNull();
    expect(cmp?.slot).toBe('weapon');
    expect(cmp?.weaponFamily).toBe('dagger_claws');
    expect(cmp?.deltas.atk).toBeGreaterThan(0);
    expect(cmp?.candidateStats.attacksPerSec).not.toBeNull();
    expect(cmp?.candidateStats.range).not.toBeNull();
    expect(cmp?.statusProc).not.toBeNull();

    // Comparaison d'une pièce déjà équipée -> deltas à 0
    const cmpEquipped = computeEquipmentComparison(
      engine.state.player,
      engine.state.player.equipped.weapon,
    );
    expect(cmpEquipped?.isEquipped).toBe(true);
    expect(cmpEquipped?.deltas.atk).toBe(0);
    expect(cmpEquipped?.deltas.critPct).toBe(0);

    // Prévisualisation Forge +0 -> +1 -> +2 -> +3
    engine.equipItem('halberd_royal');
    const atkBefore = engine.state.player.stats.atk;

    for (let expectedNext = 1; expectedNext <= MAX_FORGE_UPGRADE_LEVEL; expectedNext++) {
      const preview = getForgeUpgradePreview(engine.state.player, 'halberd_royal');
      expect(preview).not.toBeNull();
      expect(preview?.isMax).toBe(false);
      expect(preview?.nextUpgrade).toBe(expectedNext);
      expect(preview?.cost).toBe(
        getEquipmentUpgradeCost('halberd_royal', (expectedNext - 1) as 0 | 1 | 2),
      );
      expect(preview!.nextStats.atk).toBeGreaterThan(preview!.currentStats.atk);

      const res = engine.upgradeEquipment('halberd_royal');
      expect(res.success).toBe(true);
      expect(res.newUpgradeLevel).toBe(expectedNext);
    }

    const events = engine.consumeEvents();
    const forgeEvents = events.filter((e) => e.type === 'forge_upgraded');
    expect(forgeEvents).toHaveLength(3);
    expect(engine.state.player.stats.atk).toBeGreaterThan(atkBefore);
    expect(isMaxUpgrade(engine.state.player.inventory['halberd_royal']!.upgradeLevel)).toBe(
      true,
    );

    // Au rang +3, impossible de forger plus haut
    const maxPreview = getForgeUpgradePreview(engine.state.player, 'halberd_royal');
    expect(maxPreview?.isMax).toBe(true);
    expect(maxPreview?.cost).toBe(0);
    const overForge = upgradeEquipment(engine.state.player, 'halberd_royal');
    expect(overForge.success).toBe(false);
    expect(overForge.reason).toBe('max_upgrade');
  });

  it('Statuts élémentaires : roulade atténue/éteint Brûlure & Soin-velours purge les statuts négatifs', () => {
    const engine = new GameEngine({ storage });
    engine.startNewGame();
    const p = engine.state.player;
    const events: GameEvent[] = [];

    applyStatusEffect(
      p,
      { statusId: 'burn', chance: 1, durationSec: 4, potency: 8 },
      events,
      { force: true },
    );
    applyStatusEffect(
      p,
      { statusId: 'poison', chance: 1, durationSec: 6, potency: 6 },
      events,
      { force: true },
    );
    expect(hasStatus(p, 'burn')).toBe(true);
    expect(hasStatus(p, 'poison')).toBe(true);

    // Une roulade réduit la durée de brûlure, une seconde l'éteint
    const r1 = reduceBurnOnDodge(p, events);
    expect(r1.affected).toBe(true);
    const r2 = reduceBurnOnDodge(p, events);
    expect(r2.affected).toBe(true);
    expect(r2.extinguished).toBe(true);
    expect(hasStatus(p, 'burn')).toBe(false);

    // Purge via Soin-velours
    applyStatusEffect(
      p,
      { statusId: 'chill', chance: 1, durationSec: 4, potency: 0.3 },
      events,
      { force: true },
    );
    const purgedCount = purgeEntityStatuses(p, events);
    expect(purgedCount).toBeGreaterThanOrEqual(2);
    expect(hasStatus(p, 'poison')).toBe(false);
    expect(hasStatus(p, 'chill')).toBe(false);
  });

  it('Mixeur Audio 4 bus : persistance felingard_audio_prefs_v1, clamping et synchronisation', () => {
    const audio1 = new AudioEngine();
    audio1.setBusVolume('master', 0.72);
    audio1.setBusVolume('music', 0.45);
    audio1.setBusVolume('sfx', 0.9);
    audio1.setBusVolume('ambience', 0.3);
    audio1.setMuted(true);

    const raw = storage.getItem(AUDIO_PREFS_STORAGE_KEY);
    expect(raw).not.toBeNull();
    const parsed = JSON.parse(raw!);
    expect(parsed.muted).toBe(true);
    expect(parsed.master).toBeCloseTo(0.72, 2);
    expect(parsed.music).toBeCloseTo(0.45, 2);
    expect(parsed.sfx).toBeCloseTo(0.9, 2);
    expect(parsed.ambience).toBeCloseTo(0.3, 2);

    // Rechargement d'une nouvelle instance AudioEngine
    const audio2 = new AudioEngine();
    const prefs = audio2.getPrefs();
    expect(prefs.muted).toBe(true);
    expect(prefs.master).toBeCloseTo(0.72, 2);
    expect(prefs.music).toBeCloseTo(0.45, 2);
    expect(prefs.sfx).toBeCloseTo(0.9, 2);
    expect(prefs.ambience).toBeCloseTo(0.3, 2);

    // Clamping hors bornes
    audio2.setBusVolume('music', 1.8);
    audio2.setBusVolume('sfx', -0.4);
    expect(audio2.getBusVolume('music')).toBe(1);
    expect(audio2.getBusVolume('sfx')).toBe(0);

    // Anti-répétition / ducking / bestiary SFX sûrs sans WebAudio
    expect(() => {
      audio2.playUiScreenSfx('bestiary', 'open');
      audio2.duckMusic(0.5, 0.2, 0.4);
    }).not.toThrow();

    audio1.dispose();
    audio2.dispose();
  });

  it('Options gameplay indépendantes (felingard_game_options_v1) + clamping Screen-Shake', () => {
    const saved = saveGameOptions(
      {
        wildlifeDensity: 'high',
        screenShakeIntensity: 0.25,
        showDamageNumbers: false,
      },
      storage,
    );
    expect(saved).toBe(true);
    expect(storage.getItem(GAME_OPTIONS_STORAGE_KEY)).not.toBeNull();

    const loaded = loadGameOptions(storage);
    expect(loaded).toMatchObject({
      wildlifeDensity: 'high',
      screenShakeIntensity: 0.25,
      showDamageNumbers: false,
    });

    const engine = new GameEngine({ storage });
    expect(engine.state.options).toEqual(loaded);
    engine.setScreenShakeIntensity(1.9);
    expect(engine.state.options.screenShakeIntensity).toBe(1);
    engine.setScreenShakeIntensity(-0.5);
    expect(engine.state.options.screenShakeIntensity).toBe(0);
  });

  it('Déblocage Bestiaire en combat réel et incrémentation du compteur defeatedCount', () => {
    const engine = new GameEngine({ storage });
    engine.startNewGame();
    while (engine.state.dialogue.active) {
      engine.advanceDialogue();
    }
    expect(engine.state.bestiary.slime_yarn.unlocked).toBe(false);
    expect(engine.state.bestiary.slime_yarn.defeatedCount).toBe(0);

    // Trouver un Slime de Pelote en overworld et le vaincre
    const slime = engine.state.enemies.find((e) => e.typeId === 'slime_yarn' && e.state !== 'dead');
    expect(slime).toBeDefined();
    if (!slime) return;

    engine.state.player.x = slime.x - 1.2;
    engine.state.player.z = slime.z;
    engine.state.player.stats.atk = 9999;
    slime.hp = 1;

    engine.step(0.016, {
      moveX: 0,
      moveZ: 0,
      aimWorldPos: { x: slime.x, z: slime.z },
      usingPointerAim: true,
      attackPressed: true,
      attackHeld: false,
      dodgePressed: false,
      interactPressed: false,
      spellPressed: {
        flamepurr: false,
        lightnyan: false,
        freezepaw: false,
        healing_paw: false,
        aegis_purr: false,
        pounce_dash: false,
        meteor_paw: false,
      },
      toggleInventoryPressed: false,
      toggleMapPressed: false,
      pausePressed: false,
      confirmPressed: false,
    });

    expect(slime.state).toBe('dead');
    expect(engine.state.bestiary.slime_yarn.unlocked).toBe(true);
    expect(engine.state.bestiary.slime_yarn.defeatedCount).toBe(1);
    // Vérifie qu'une sauvegarde a bien été déclenchée sur premier déblocage
    expect(storage.getItem(SAVE_STORAGE_KEY)).not.toBeNull();
  });

  it('Normalisation Bestiaire : états vides et rétroactifs', () => {
    const fresh = createInitialBestiaryState();
    expect(Object.keys(fresh)).toHaveLength(17);
    expect(Object.values(fresh).every((e) => !e.unlocked && e.defeatedCount === 0)).toBe(true);

    const normalized = normalizeBestiaryState(undefined, ['boss_dragon_claw']);
    expect(normalized.boss_dragon_claw.unlocked).toBe(true);
    expect(normalized.boss_dragon_claw.defeatedCount).toBe(1);
    expect(normalized.slime_yarn.unlocked).toBe(false);
  });
});
