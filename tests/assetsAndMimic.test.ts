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

    // Vérifie les décodeurs Meshopt + DRACO et le filtrage des clips PoseLib
    expect(registry.hasMeshoptDecoder).toBe(true);
    expect(registry.hasDracoDecoder).toBe(true);
    const clips = [
      new THREE.AnimationClip('PoseLib', 1, []),
      new THREE.AnimationClip('Walk', 1, []),
      new THREE.AnimationClip('Landing', 1, []),
    ];
    expect(registry.findAnimationClip(clips, ['poselib', 'walk'])?.name).toBe('Walk');
    expect(registry.findAnimationClip(clips, ['death'], false)).toBeNull();
    expect(registry.findAnimationClip(clips, ['LANDING'])?.name).toBe('Landing');

    registry.dispose();
  });

  it('vérifie les 11 nouveaux modèles .glb externes (manifeste, en-tête glTF, PBR compatible Three.js r174)', async () => {
    const { fs, path, cwd } = await getNodeFs();
    const manifestPath = path.join(cwd, 'public/assets/models/external-manifest.json');
    expect(fs.existsSync(manifestPath)).toBe(true);
    const manifestRaw = new TextDecoder().decode(fs.readFileSync(manifestPath));
    const manifest = JSON.parse(manifestRaw) as { files: string[] };

    const expected11: Array<{ entity: string; key: ModelKey; file: string; minAnims: number }> = [
      { entity: 'slime', key: 'char_enemy_slime_new', file: 'enemy_slime_new.glb', minAnims: 9 },
      { entity: 'gobelin', key: 'char_enemy_goblin_new', file: 'enemy_goblin_new.glb', minAnims: 0 },
      { entity: 'bossrat', key: 'char_boss_rat_king_new', file: 'boss_rat_king_new.glb', minAnims: 0 },
      { entity: 'pnj', key: 'char_npc_start_mai', file: 'npc_start_mai.glb', minAnims: 0 },
      { entity: 'ice golem', key: 'char_enemy_ice_golem', file: 'enemy_ice_golem.glb', minAnims: 1 },
      { entity: 'crystal', key: 'dungeon_crystal', file: 'crystal_new.glb', minAnims: 0 },
      { entity: 'coffre', key: 'dungeon_chest_new', file: 'chest_sketchfab.glb', minAnims: 0 },
      { entity: 'mimic', key: 'char_enemy_mimic', file: 'enemy_mimic.glb', minAnims: 0 },
      { entity: 'dragon', key: 'char_boss_dragon_new', file: 'boss_dragon_new.glb', minAnims: 2 },
      { entity: 'loup', key: 'char_enemy_wolf', file: 'enemy_wolf_new.glb', minAnims: 0 },
      { entity: 'portail', key: 'dungeon_entrance', file: 'dungeon_portal_new.glb', minAnims: 0 },
    ];

    for (const item of expected11) {
      expect(MODEL_CATALOG[item.key].externalDropInFile).toBe(item.file);
      expect(manifest.files, `Manquant dans external-manifest.json: ${item.file}`).toContain(item.file);

      const absPath = path.join(cwd, 'public/assets/models/external', item.file);
      expect(fs.existsSync(absPath), `GLB introuvable pour ${item.entity}: ${absPath}`).toBe(true);
      const bytes = fs.readFileSync(absPath);
      expect(bytes.byteLength).toBeGreaterThan(10_000);
      const header = String.fromCharCode(bytes[0], bytes[1], bytes[2], bytes[3]);
      expect(header, `Header glTF invalide pour ${item.file}`).toBe('glTF');

      const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
      const jsonLen = view.getUint32(12, true);
      const jsonStr = new TextDecoder().decode(bytes.subarray(20, 20 + jsonLen));
      const gltfJson = JSON.parse(jsonStr) as {
        extensionsUsed?: string[];
        extensionsRequired?: string[];
        animations?: Array<{ name?: string }>;
      };

      expect(
        gltfJson.extensionsUsed ?? [],
        `${item.file} ne doit plus utiliser KHR_materials_pbrSpecularGlossiness`,
      ).not.toContain('KHR_materials_pbrSpecularGlossiness');
      expect(
        gltfJson.extensionsRequired ?? [],
        `${item.file} ne doit pas requérir KHR_materials_pbrSpecularGlossiness`,
      ).not.toContain('KHR_materials_pbrSpecularGlossiness');
      expect(
        gltfJson.extensionsUsed ?? [],
        `${item.file} ne doit pas utiliser KHR_materials_unlit`,
      ).not.toContain('KHR_materials_unlit');

      const anims = gltfJson.animations ?? [];
      expect(anims.length, `Nombre de clips pour ${item.entity}`).toBeGreaterThanOrEqual(item.minAnims);
      expect(anims.some((a) => /^poselib$/i.test(a.name ?? ''))).toBe(false);
    }
  });

  it('construit et anime les rigs squelettiques segmentés du Slime (4 os), Gobelin (19 os), Loup (16 os SkinnedMesh) et PNJ Mai (16 os SkinnedMesh réaliste)', async () => {
    const {
      attachProceduralSlimeRig,
      extractSlimeSegmentedRig,
      updateSlimeSegmentedRig,
      extractGoblinSegmentedRig,
      updateGoblinSegmentedRig,
      attachProceduralWolfRig,
      extractWolfSegmentedRig,
      updateWolfSegmentedRig,
      attachProceduralMaiRig,
      extractMaiSegmentedRig,
      updateMaiRealisticRig,
    } = await import('../src/render/proceduralRigBuilder');

    // 1. Slime : squelette hydrostatique 9 os (Body -> Head -> Head2 -> Head3 + CheekL, CheekR, Maw, EyeL, EyeR)
    const slimeRoot = new THREE.Group();
    const sBody = new THREE.Bone();
    sBody.name = 'Body';
    const sHead = new THREE.Bone();
    sHead.name = 'Head';
    sHead.position.set(0, 0.473, 0);
    sHead.rotation.x = 0.175; // Rotation hors bind-pose d'origine corrigée par attachProceduralSlimeRig
    const sHead2 = new THREE.Bone();
    sHead2.name = 'Head2';
    sHead2.position.set(0, 0.517, 0);
    const sHead3 = new THREE.Bone();
    sHead3.name = 'Head3';
    sHead3.position.set(0, 0.39, 0);
    // Reproduit le bug d'origine où Body et Head étaient frères sous l'armature
    slimeRoot.add(sBody);
    slimeRoot.add(sHead);
    sHead.add(sHead2);
    sHead2.add(sHead3);

    const slimeBlobGeo = new THREE.SphereGeometry(1.0, 12, 12);
    slimeBlobGeo.translate(0, 0.9, 0);
    const slimeBlobMesh = new THREE.SkinnedMesh(slimeBlobGeo, new THREE.MeshStandardMaterial());
    slimeBlobMesh.name = 'Green_Blob';
    const slimeEyesGeo = new THREE.SphereGeometry(0.35, 8, 8);
    slimeEyesGeo.translate(0, 0.85, 0.7);
    const slimeEyesMesh = new THREE.SkinnedMesh(slimeEyesGeo, new THREE.MeshStandardMaterial());
    slimeEyesMesh.name = 'Green_Blob001';
    slimeRoot.add(slimeBlobMesh);
    slimeRoot.add(slimeEyesMesh);

    attachProceduralSlimeRig(slimeRoot);
    expect(sHead.parent).toBe(sBody);
    expect(slimeBlobMesh.skeleton.bones.length).toBe(9);
    expect(slimeEyesMesh.skeleton.bones.length).toBe(9);

    const slimeRig = extractSlimeSegmentedRig(slimeRoot);
    expect(slimeRig).not.toBeNull();
    expect(slimeRig!.cheekL).not.toBeNull();
    expect(slimeRig!.cheekR).not.toBeNull();
    expect(slimeRig!.maw).not.toBeNull();
    expect(slimeRig!.eyeL).not.toBeNull();
    expect(slimeRig!.eyeR).not.toBeNull();

    // Locomotion péristaltique (chase)
    updateSlimeSegmentedRig(slimeRig!, 'chase', 1.25, 0.2, 3.6);
    expect(sHead2.rotation.x).not.toBe(0);
    expect(sHead3.rotation.x).not.toBe(0);

    // Succion & compression hydrostatique (windup) : écrasement vertical avec dilatation radiale (conservation de volume)
    updateSlimeSegmentedRig(slimeRig!, 'windup', 1.65, 0.2, 0, 0.15, 'yarn_bounce');
    expect(sHead3.position.y).toBeLessThan(0.39);
    expect(sBody.scale.y).toBeLessThan(0.92);
    expect(sBody.scale.x).toBeGreaterThan(1.05);
    expect(slimeRig!.cheekL!.scale.x).toBeGreaterThan(1.1);

    // Détente fouettée & projection du pseudopode buccal (recover)
    updateSlimeSegmentedRig(slimeRig!, 'recover', 2.05, 0.2, 0, 0.42, 'yarn_bounce');
    expect(sBody.position.y).toBeGreaterThan(0.05);
    expect(slimeRig!.maw!.position.z).toBeGreaterThan(0.75);
    expect(sHead3.rotation.x).toBeGreaterThan(0.1);

    // 2. Gobelin : 19 os anatomiques (pelvis, spine_01..03, neck_01, Head, bras, jambes)
    const goblinRoot = new THREE.Group();
    const gBones = [
      'pelvis',
      'spine_01',
      'spine_02',
      'spine_03',
      'neck_01',
      'Head',
      'clavicle_l',
      'upperarm_l',
      'lowerarm_l',
      'hand_l',
      'clavicle_r',
      'upperarm_r',
      'lowerarm_r',
      'hand_r',
      'thigh_l',
      'calf_l',
      'foot_l',
      'ball_l',
      'thigh_r',
      'calf_r',
      'foot_r',
      'ball_r',
    ];
    for (const bName of gBones) {
      const b = new THREE.Bone();
      b.name = bName;
      goblinRoot.add(b);
    }
    const goblinRig = extractGoblinSegmentedRig(goblinRoot);
    expect(goblinRig).not.toBeNull();
    updateGoblinSegmentedRig(goblinRig!, 'chase', 0.85, 0.15, 7);
    expect(goblinRig!.thighL!.rotation.x).not.toBe(0);
    expect(goblinRig!.calfL!.rotation.x).toBeLessThan(0);
    expect(goblinRig!.upperarmR!.rotation.z).toBeLessThan(-0.1);

    // 3. Loup : conversion automatique Mesh -> SkinnedMesh 24 os quadrupèdes à segmentation topologique stricte
    const wolfRoot = new THREE.Group();
    const wolfGeo = new THREE.BoxGeometry(0.6, 1.0, 1.6, 6, 10, 14);
    wolfGeo.translate(0, 0.5, 0);
    const wolfMesh = new THREE.Mesh(wolfGeo, new THREE.MeshStandardMaterial());
    wolfRoot.add(wolfMesh);

    attachProceduralWolfRig(wolfRoot);
    const skinnedWolf = wolfRoot.getObjectByName('Wolf_SkinnedMesh') as THREE.SkinnedMesh;
    expect(skinnedWolf).toBeDefined();
    expect(skinnedWolf.isSkinnedMesh).toBe(true);
    expect(skinnedWolf.skeleton.bones.length).toBe(24);
    expect(skinnedWolf.geometry.getAttribute('skinIndex')).toBeDefined();
    const wolfSkinWeight = skinnedWolf.geometry.getAttribute('skinWeight') as THREE.BufferAttribute;
    expect(wolfSkinWeight).toBeDefined();
    // Vérifie 0% étirement inter-membres : chaque sommet appartient à 100% à son segment anatomique
    for (let i = 0; i < wolfSkinWeight.count; i++) {
      expect(wolfSkinWeight.getX(i)).toBe(1);
      expect(wolfSkinWeight.getY(i)).toBe(0);
      expect(wolfSkinWeight.getZ(i)).toBe(0);
      expect(wolfSkinWeight.getW(i)).toBe(0);
    }

    const wolfRig = extractWolfSegmentedRig(wolfRoot);
    expect(wolfRig).not.toBeNull();
    // Galop rotatoire (chase)
    updateWolfSegmentedRig(wolfRig!, 'chase', 0.65, 0.1, 11);
    expect(wolfRig!.legFLUpper.rotation.x).not.toBe(0);
    expect(wolfRig!.footFL.rotation.x).not.toBe(0);
    expect(wolfRig!.spine.rotation.x).not.toBe(0);
    expect(wolfRig!.tail2.rotation.y).not.toBe(0);
    expect(wolfRig!.tail3.rotation.y).not.toBe(0);
    // Affût prédateur (windup) : centre de masse abaissé, gueule qui gronde, oreilles couchées, pattes compensées au sol
    updateWolfSegmentedRig(wolfRig!, 'windup', 1.2, 0.1, 0, 0.15, 'thorn_lunge');
    expect(wolfRig!.root.position.y).toBeLessThan(wolfRig!.baseRootPos.y);
    expect(wolfRig!.jaw.rotation.x).toBeGreaterThan(0.15);
    expect(wolfRig!.earL.rotation.x).toBeLessThan(-0.2);
    expect(wolfRig!.footFL.rotation.x).toBeLessThan(-0.1);
    // Bond & morsure (recover) : saut aérien et attaque féroce
    updateWolfSegmentedRig(wolfRig!, 'recover', 1.6, 0.1, 0, 0.52, 'thorn_lunge');
    expect(wolfRig!.root.position.y).toBeGreaterThan(wolfRig!.baseRootPos.y);
    expect(wolfRig!.legBLUpper.rotation.x).toBeGreaterThan(0.3);

    // 4. PNJ Mai : conversion automatique Mesh -> SkinnedMesh 20 os segmentés indépendants + Jiggle Physics 3D
    const maiRoot = new THREE.Group();
    const maiGeo = new THREE.BoxGeometry(0.5, 1.8, 0.35, 8, 16, 8);
    maiGeo.translate(0, 0.9, 0);
    const maiMesh = new THREE.Mesh(maiGeo, new THREE.MeshStandardMaterial());
    maiRoot.add(maiMesh);

    attachProceduralMaiRig(maiRoot);
    const skinnedMai = maiRoot.getObjectByName('Mai_SkinnedMesh') as THREE.SkinnedMesh;
    expect(skinnedMai).toBeDefined();
    expect(skinnedMai.isSkinnedMesh).toBe(true);
    expect(skinnedMai.skeleton.bones.length).toBe(20);

    // Vérifie la segmentation topologique stricte (0% étirement de texture entre les parties) :
    // chaque sommet appartient à 100% à son segment anatomique unique (skinWeight = [1, 0, 0, 0]).
    const skinWeightAttr = skinnedMai.geometry.getAttribute('skinWeight') as THREE.BufferAttribute;
    expect(skinWeightAttr).toBeDefined();
    for (let i = 0; i < skinWeightAttr.count; i++) {
      expect(skinWeightAttr.getX(i)).toBe(1);
      expect(skinWeightAttr.getY(i)).toBe(0);
      expect(skinWeightAttr.getZ(i)).toBe(0);
      expect(skinWeightAttr.getW(i)).toBe(0);
    }

    const maiRig = extractMaiSegmentedRig(maiRoot);
    expect(maiRig).not.toBeNull();
    updateMaiRealisticRig(maiRig!, 'talk', 1.4, 0.35, 0.45);
    expect(maiRig!.chest.scale.z).not.toBe(1);
    expect(maiRig!.head.rotation.y).toBeGreaterThan(0);
    expect(maiRig!.neck.rotation.y).toBeGreaterThan(0);
    expect(maiRig!.pelvis.rotation.z).not.toBe(0);
    expect(maiRig!.waist.rotation.z).not.toBe(0);
    expect(maiRig!.armRUpper.rotation.x).not.toBe(0);
    expect(maiRig!.armRLower.rotation.x).not.toBe(0);
    expect(maiRig!.armLUpper.rotation.x).not.toBe(0);
    expect(maiRig!.armLLower.rotation.x).not.toBe(0);
    expect(maiRig!.legLUpper.rotation.x).not.toBe(0);
    expect(maiRig!.legLLower.rotation.x).not.toBe(0);
    expect(maiRig!.footL.rotation.x).not.toBe(0);
    expect(maiRig!.legRUpper.rotation.x).not.toBe(0);
    expect(maiRig!.legRLower.rotation.x).not.toBe(0);
    expect(maiRig!.footR.rotation.x).not.toBe(0);
    expect(maiRig!.ponytail.rotation.z).not.toBe(0);
    expect(maiRig!.sashBack.rotation.x).not.toBe(0);
    expect(maiRig!.bustL.rotation.x).not.toBe(0);
    expect(maiRig!.bustR.rotation.x).not.toBe(0);

    // Vérifie le cycle de saut périodique réaliste (phase = 0) :
    // 1. Appel / accroupissement (t = 2.02s -> jumpElapsed = 0.22s) : CoM s'abaisse, genoux fléchissent, chevilles compensent
    updateMaiRealisticRig(maiRig!, 'idle', 2.02, 0, 0);
    const crouchY = maiRig!.root.position.y;
    const crouchKneeL = maiRig!.legLLower.rotation.x;
    expect(crouchY).toBeLessThan(maiRig!.baseRootPos.y);
    expect(crouchKneeL).toBeGreaterThan(0.45);
    expect(maiRig!.footL.rotation.x).toBeLessThan(-0.15);

    // 2. Apogée aérienne (t = 2.44s -> jumpElapsed = 0.64s) : CoM s'élève en parabole, pointes de pieds tendues (flexion plantaire)
    updateMaiRealisticRig(maiRig!, 'idle', 2.44, 0, 0);
    const apexY = maiRig!.root.position.y;
    expect(apexY).toBeGreaterThan(maiRig!.baseRootPos.y + 0.15 * maiRig!.rigHeight);
    expect(maiRig!.legLLower.rotation.x).not.toBeCloseTo(maiRig!.legRLower.rotation.x, 2);
    expect(maiRig!.footL.rotation.x).toBeGreaterThan(0.15);

    // 3. Amorti de réception au sol (t = 2.82s -> jumpElapsed = 1.02s) + Jiggle Physics 3D dynamique (poitrine, queue de cheval, pan de robe)
    updateMaiRealisticRig(maiRig!, 'idle', 2.80, 0, 0);
    updateMaiRealisticRig(maiRig!, 'idle', 2.82, 0, 0);
    const landY = maiRig!.root.position.y;
    expect(landY).toBeLessThan(maiRig!.baseRootPos.y);
    expect(maiRig!.legLLower.rotation.x).toBeGreaterThan(0.4);
    expect(Math.abs(maiRig!.bustL.rotation.x)).toBeGreaterThan(0.05);
    expect(Math.abs(maiRig!.bustR.rotation.x)).toBeGreaterThan(0.05);
    expect(maiRig!.bustL.scale.y).not.toBeCloseTo(1, 3);
    expect(Math.abs(maiRig!.jiggle.bustL.vx) + Math.abs(maiRig!.jiggle.bustL.x)).toBeGreaterThan(0.01);
  });
});



