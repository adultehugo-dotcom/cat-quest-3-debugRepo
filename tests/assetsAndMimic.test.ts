import { describe, expect, it } from 'vitest';
import * as THREE from 'three';
import { GameEngine } from '../src/game/gameEngine';
import { createEnemyInstance, updateEnemies } from '../src/game/enemyAI';
import { createMemoryStorage } from '../src/game/saveSystem';
import { ENEMIES } from '../src/data/enemiesData';
import { BESTIARY_ENTRIES, BESTIARY_ORDER } from '../src/data/bestiaryData';
import { OVERWORLD_DATA } from '../src/data/worldData';
import { NEW_ISLANDS } from '../src/data/worldIslands';
import { DUNGEONS } from '../src/data/dungeonsData';
import {
  EXTERNAL_DROP_IN_SPECS,
  HIGH_POLY_TRIANGLE_THRESHOLD,
  MODEL_CATALOG,
  ModelRegistry,
  type ModelKey,
} from '../src/render/modelRegistry';
import type { GameEvent, InputState } from '../src/game/types';

interface MinimalNodeFs {
  existsSync(p: string): boolean;
  readFileSync(p: string): Uint8Array;
}

interface MinimalNodePath {
  join(...segs: string[]): string;
}

async function getNodeFs(): Promise<{ fs: MinimalNodeFs; path: MinimalNodePath; cwd: string }> {
  const fs = (await import(/* @vite-ignore */ 'node:' + 'fs')) as unknown as MinimalNodeFs;
  const path = (await import(/* @vite-ignore */ 'node:' + 'path')) as unknown as MinimalNodePath;
  const proc = (globalThis as unknown as { process?: { cwd(): string } }).process;
  return { fs, path, cwd: proc ? proc.cwd() : '.' };
}

function createIdleInput(overrides: Partial<InputState> = {}): InputState {
  return {
    moveX: 0,
    moveZ: 0,
    attackPressed: false,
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
    aimWorldPos: null,
    usingPointerAim: false,
    toggleInventoryPressed: false,
    toggleMapPressed: false,
    pausePressed: false,
    confirmPressed: false,
    ...overrides,
  };
}

describe('Nouvel ennemi Mimic — Déguisement, embuscade, combat & spawns mondiaux', () => {
  it('démarre déguisé en coffre et se révèle à proximité (<= 3.2u) puis passe en poursuite', () => {
    const mimic = createEnemyInstance({
      id: 'test_mimic_prox',
      typeId: 'mimic',
      x: 20,
      z: 20,
    });
    expect(mimic.state).toBe('disguised');
    expect(ENEMIES.mimic.maxHp).toBeGreaterThanOrEqual(150);
    expect(ENEMIES.mimic.goldReward).toBeGreaterThanOrEqual(140);

    const engine = new GameEngine({ storage: createMemoryStorage() });
    engine.startNewGame();
    engine.state.dialogue.active = false;
    engine.state.player.x = 22.0;
    engine.state.player.z = 20.0;

    const events: GameEvent[] = [];
    updateEnemies([mimic], engine.state.player, [], 'overworld', 0.05, events);

    expect(mimic.state).toBe('reveal');
    expect(events.some((e) => e.type === 'mimic_reveal')).toBe(true);

    // Fin de la phase d'embuscade (0.52s) -> passage en chase
    updateEnemies([mimic], engine.state.player, [], 'overworld', 0.6, events);
    expect(mimic.state).toBe('chase');
  });

  it('se présente comme un coffre interactif [E] et déclenche son embuscade à l’interaction', () => {
    const engine = new GameEngine({ storage: createMemoryStorage() });
    engine.startNewGame();
    engine.state.dialogue.active = false;

    const mimic = engine.state.enemies.find((e) => e.typeId === 'mimic');
    expect(mimic).toBeDefined();
    expect(mimic!.state).toBe('disguised');

    engine.state.player.x = mimic!.x - 2.6;
    engine.state.player.z = mimic!.z;
    engine.step(0.016, createIdleInput({ interactPressed: true }));

    expect(mimic!.state).toBe('reveal');
    expect(
      engine.state.events.some(
        (ev) => ev.type === 'toast' && (ev.text ?? '').toLowerCase().includes('mimic'),
      ),
    ).toBe(true);
  });

  it('se révèle lorsqu’il est attaqué, débloque le Bestiaire à sa mort et réapparaît déguisé en overworld', () => {
    const engine = new GameEngine({ storage: createMemoryStorage() });
    engine.startNewGame();
    engine.state.dialogue.active = false;

    const mimic = engine.state.enemies.find((e) => e.typeId === 'mimic')!;
    expect(mimic.state).toBe('disguised');

    engine.state.player.x = mimic.x - 1.6;
    engine.state.player.z = mimic.z;
    engine.state.player.facingX = 1;
    engine.state.player.stats.atk = 500;
    const goldBefore = engine.state.player.gold;

    engine.step(0.016, createIdleInput({ attackPressed: true }));
    expect(mimic.state).toBe('dead');
    // Laisse les pièces d'or physiques lâchées par le Mimic être aimantées vers le joueur
    for (let f = 0; f < 40; f++) {
      engine.step(0.05, createIdleInput());
    }
    expect(engine.state.player.gold).toBeGreaterThanOrEqual(
      goldBefore + ENEMIES.mimic.goldReward,
    );
    expect(engine.state.bestiary.mimic.unlocked).toBe(true);
    expect(engine.state.bestiary.mimic.defeatedCount).toBe(1);
    expect(BESTIARY_ORDER).toContain('mimic');
    expect(BESTIARY_ENTRIES.mimic.lore.length).toBeGreaterThan(10);

    // Réapparition overworld (joueur à > 25 u) : le Mimic reprend son déguisement de coffre
    engine.state.player.x = mimic.homeX + 35;
    engine.state.player.z = mimic.homeZ;
    updateEnemies([mimic], engine.state.player, [], 'overworld', 40, []);
    expect(mimic.state).toBe('disguised');
    expect(mimic.hp).toBe(mimic.maxHp);
  });

  it('apparaît partout dans le monde : Félingard, îles périphériques et les 6 donjons', () => {
    const owMimics = OVERWORLD_DATA.camps
      .flatMap((c) => c.spawns)
      .filter((s) => s.typeId === 'mimic');
    expect(owMimics.length).toBeGreaterThanOrEqual(3);
    for (const m of owMimics) {
      // Hors de la zone sûre du village Miaou-bourg (r > 14)
      expect(Math.hypot(m.x, m.z)).toBeGreaterThan(14);
    }

    const islandMimicCount = Object.values(NEW_ISLANDS).reduce(
      (acc, isl) =>
        acc + isl.camps.flatMap((c) => c.spawns).filter((s) => s.typeId === 'mimic').length,
      0,
    );
    expect(islandMimicCount).toBeGreaterThanOrEqual(6);

    for (const [dungeonId, dungeon] of Object.entries(DUNGEONS)) {
      const hasMimic = dungeon.spawns.some((s) => s.typeId === 'mimic');
      expect(hasMimic, `Donjon ${dungeonId} doit contenir au moins un Mimic`).toBe(true);
    }
  });
});

describe('Catalogue 3D, Assets GLB CC0 sur disque & Fallbacks sécurisés sans 404', () => {
  const REQUIRED_NEW_KEYS: readonly ModelKey[] = [
    'nature_grass_1',
    'nature_grass_2',
    'nature_grass_3',
    'nature_grass_4',
    'nature_grass_5',
    'nature_grass_6',
    'nature_flower_1',
    'nature_flower_2',
    'nature_flower_3',
    'nature_flower_4',
    'nature_flower_5',
    'nature_flower_6',
    'nature_mushroom_1',
    'nature_mushroom_2',
    'nature_mushroom_3',
    'nature_mushroom_4',
    'nature_mushroom_5',
    'prop_quest_board',
    'prop_quest_poster_1',
    'prop_quest_poster_2',
    'prop_gothic_throne',
    'prop_cheese_1',
    'prop_cheese_2',
    'prop_cheese_3',
    'dungeon_chest_new',
    'dungeon_chest_new_gold',
    'char_npc_start_mai',
    'char_little_spirit',
    'char_enemy_skeleton_crossbow',
    'item_skeleton_crossbow',
    'char_enemy_slime_new',
    'char_enemy_ice_golem',
    'char_enemy_goblin_new',
    'char_enemy_mimic',
    'char_boss_rat_king_new',
    'char_mouse_1',
    'char_mouse_2',
    'char_mouse_3',
    'char_boss_dragon_new',
  ];

  it('référence toutes les 17 nouvelles familles dans MODEL_CATALOG et vérifie les 28 fichiers .glb CC0 sur disque', async () => {
    expect(HIGH_POLY_TRIANGLE_THRESHOLD).toBe(40_000);
    expect(EXTERNAL_DROP_IN_SPECS.length).toBeGreaterThanOrEqual(13);

    const { fs, path, cwd } = await getNodeFs();
    const publicDir = path.join(cwd, 'public');
    let verifiedGlbCount = 0;

    for (const key of REQUIRED_NEW_KEYS) {
      const spec = MODEL_CATALOG[key];
      expect(spec, `Clé manquante dans MODEL_CATALOG: ${key}`).toBeDefined();
      if (spec.path) {
        const relPath = spec.path.replace(/^\.\//, '');
        const absPath = path.join(publicDir, relPath);
        expect(fs.existsSync(absPath), `Fichier GLB introuvable: ${absPath}`).toBe(true);
        const bytes = fs.readFileSync(absPath);
        const header = String.fromCharCode(bytes[0], bytes[1], bytes[2], bytes[3]);
        expect(header, `En-tête binaire glTF invalide pour ${relPath}`).toBe('glTF');
        verifiedGlbCount++;
      }
    }
    expect(verifiedGlbCount).toBeGreaterThanOrEqual(28);
  });

  it('instancie proprement les fallbacks Stylized PBR sans crash si les drop-ins externes sont absents', () => {
    const registry = new ModelRegistry();
    for (const key of REQUIRED_NEW_KEYS) {
      const inst = registry.instantiate(key);
      expect(inst.root).toBeInstanceOf(THREE.Group);
      let meshCount = 0;
      inst.root.traverse((obj) => {
        if ((obj as THREE.Mesh).isMesh) meshCount++;
      });
      expect(meshCount, `Modèle fallback vide pour ${key}`).toBeGreaterThanOrEqual(1);
    }

    // Vérifie que le Mimic fallback expose bien son couvercle articulé `chest_lid`
    const mimicInst = registry.instantiate('char_enemy_mimic');
    expect(mimicInst.root.getObjectByName('chest_lid')).toBeDefined();

    // Vérifie que le Petit Esprit fallback expose `spirit_halo`
    const spiritInst = registry.instantiate('char_little_spirit');
    expect(spiritInst.root.getObjectByName('spirit_halo')).toBeDefined();

    registry.dispose();
  });
});
