import * as THREE from 'three';
import { describe, expect, it } from 'vitest';
import { solveHeroEarPose } from '../src/art/equipmentRig';
import { createHeroFrameSockets, sampleHeroFrameSockets } from '../src/art/spriteHero';
import { TextureRegistry } from '../src/art/textureRegistry';
import { computeWeatherMix, WeatherAudioController } from '../src/audio/weatherAudio';
import { clampToIsland } from '../src/data/worldData';
import { updateTelegraphs } from '../src/game/enemyAI';
import { GameEngine } from '../src/game/gameEngine';
import { normalize, resolveCircleAABB } from '../src/game/math';
import { EntityRenderer } from '../src/render/entityRenderer';
import { FloatingTextManager } from '../src/render/floatingText';
import { MODEL_CATALOG, ModelRegistry } from '../src/render/modelRegistry';
import { DioramaSSAOPass } from '../src/render/sceneManager';
import { createWaterMaterial } from '../src/render/shaders/waterShader';
import { resolveWildlifeCounts, WildlifeSystem } from '../src/render/wildlifeSystem';
import { WorldRenderer } from '../src/render/worldRenderer';

interface FakeEl {
  className: string;
  textContent: string;
  style: Record<string, string>;
  children: FakeEl[];
  appendChild(child: FakeEl): FakeEl;
  remove(): void;
}

function createFakeElement(): FakeEl {
  const children: FakeEl[] = [];
  const el: FakeEl = {
    className: '',
    textContent: '',
    style: {},
    children,
    appendChild(child: FakeEl): FakeEl {
      children.push(child);
      return child;
    },
    remove() {
      // no-op for pool disposal test
    },
  };
  return el;
}

describe('Optimisations de performances sans perte visuelle', () => {
  it('DioramaSSAOPass masque transparents/sprites/skipSSAO sans traverser les branches invisibles et restaure exactement les visibilités', () => {
    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(45, 16 / 9, 0.1, 100);

    const opaqueMesh = new THREE.Mesh(
      new THREE.BoxGeometry(1, 1, 1),
      new THREE.MeshStandardMaterial({ color: 0xffffff }),
    );
    const transparentMesh = new THREE.Mesh(
      new THREE.PlaneGeometry(1, 1),
      new THREE.MeshBasicMaterial({ transparent: true, opacity: 0.5 }),
    );
    const skipGroup = new THREE.Group();
    skipGroup.userData.skipSSAO = true;
    const childInSkip = new THREE.Mesh(
      new THREE.BoxGeometry(1, 1, 1),
      new THREE.MeshStandardMaterial(),
    );
    skipGroup.add(childInSkip);

    const invisibleGroup = new THREE.Group();
    invisibleGroup.visible = false;
    const childInInvisible = new THREE.Mesh(
      new THREE.BoxGeometry(1, 1, 1),
      new THREE.MeshBasicMaterial({ transparent: true }),
    );
    invisibleGroup.add(childInInvisible);

    const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ color: 0xffffff }));
    scene.add(opaqueMesh, transparentMesh, skipGroup, invisibleGroup, sprite);

    const pass = new DioramaSSAOPass(scene, camera, 320, 180);
    pass.overrideVisibility();

    expect(opaqueMesh.visible).toBe(true);
    expect(transparentMesh.visible).toBe(false);
    expect(skipGroup.visible).toBe(false);
    expect(childInSkip.visible).toBe(true);
    expect(invisibleGroup.visible).toBe(false);
    expect(childInInvisible.visible).toBe(true);
    expect(sprite.visible).toBe(false);

    pass.restoreVisibility();

    expect(opaqueMesh.visible).toBe(true);
    expect(transparentMesh.visible).toBe(true);
    expect(skipGroup.visible).toBe(true);
    expect(invisibleGroup.visible).toBe(false);
    expect(sprite.visible).toBe(true);

    pass.dispose();
  });

  it('FloatingTextManager réutilise son pool DOM sans fuite et supporte la projection zéro-allocation', () => {
    const prevDocument = globalThis.document;
    const container = createFakeElement();
    (globalThis as unknown as { document: { createElement: () => ReturnType<typeof createFakeElement> } }).document = {
      createElement: () => createFakeElement(),
    };

    try {
      const manager = new FloatingTextManager(container as unknown as HTMLElement);
      let outUsedCount = 0;

      const project = (
        x: number,
        y: number,
        z: number,
        out?: { x: number; y: number; visible: boolean },
      ) => {
        if (out) {
          outUsedCount += 1;
          out.x = x * 10 + 100;
          out.y = z * 10 + 100 - y;
          out.visible = true;
          return out;
        }
        return { x: x * 10 + 100, y: z * 10 + 100 - y, visible: true };
      };

      // 3 vagues successives de 40 textes (= 120 spawns) doivent rester bornées au pool (<= 45 nœuds)
      for (let wave = 0; wave < 3; wave++) {
        for (let i = 0; i < 40; i++) {
          manager.spawn(
            i,
            1,
            wave,
            `${10 + i}`,
            i % 3 === 0 ? 'crit' : 'damage',
            0.2,
          );
        }
        // FloatingTextManager borne safeDt à 0.05 s : 6 pas = 0.30 s > 0.2 s
        for (let step = 0; step < 6; step++) {
          manager.update(0.05, project);
        }
      }

      expect(outUsedCount).toBeGreaterThan(0);
      expect(container.children.length).toBeLessThanOrEqual(45);
      const stats = manager.getPoolStats();
      expect(stats.active).toBe(0);
      expect(stats.pooled).toBeGreaterThan(0);
      expect(stats.active + stats.pooled).toBeLessThanOrEqual(45);

      manager.dispose();
    } finally {
      (globalThis as unknown as { document: Document | undefined }).document = prevDocument;
    }
  });

  it('WildlifeSystem ajuste InstancedMesh.count/visible et réutilise les objets de densité mis en cache', () => {
    const c1 = resolveWildlifeCounts('normal');
    const c2 = resolveWildlifeCounts('normal');
    expect(c1).toBe(c2);

    const scene = new THREE.Scene();
    const wildlife = new WildlifeSystem(scene);
    const engine = new GameEngine();
    engine.startNewGame();

    wildlife.update(engine.state, 0.016, {
      nightFactor: 0,
      sunsetFactor: 0,
      stormIntensity: 0,
    } as never);

    const root = scene.getObjectByName('WildlifeRoot')!;
    const instancedMeshes: THREE.InstancedMesh[] = [];
    root.traverse((obj) => {
      if (obj instanceof THREE.InstancedMesh) {
        instancedMeshes.push(obj);
      }
    });
    expect(instancedMeshes.length).toBe(5);

    const diag = wildlife.getDiagnostics();
    expect(diag.activeBirds).toBe(c1.birds);
    expect(diag.activeDolphins).toBe(0);

    // Le mesh dauphins avec 0 instances actives doit être invisible et count = 0
    const dolphinMesh = instancedMeshes.find((m) => m.name === 'WildlifeDolphins')!;
    expect(dolphinMesh.count).toBe(0);
    expect(dolphinMesh.visible).toBe(false);

    wildlife.dispose();
  });

  it('waterShader préserve toutes les fonctionnalités visuelles tout en ajoutant les courts-circuits GLSL sans perte', () => {
    const mat = createWaterMaterial({
      coastIslands: [
        new THREE.Vector4(0, 0, 52.5, 1),
        new THREE.Vector4(110, -20, 31, 0),
      ],
    });

    expect(mat.fragmentShader).toContain('computeCaustics');
    expect(mat.fragmentShader).toContain('sharpGlint');
    expect(mat.fragmentShader).toContain('windRow');
    expect(mat.fragmentShader).toContain('whitecaps');
    expect(mat.fragmentShader).toContain('shoreContact');
    expect(mat.fragmentShader).toContain('uIslandCoasts[8]');
    // Courts-circuits mathématiquement sans perte
    expect(mat.fragmentShader).toContain('if (shallowMask > 0.001 && uCausticsIntensity > 0.001)');
    expect(mat.fragmentShader).toContain('if (NdotH > 0.90 && uSunGlintIntensity > 0.001)');
    expect(mat.fragmentShader).toContain('if (dot(fromCenter, fromCenter) > bound * bound) continue;');
    expect(mat.vertexShader).toContain('if (dot(fromCenter, fromCenter) > bound * bound) continue;');

    mat.dispose();
  });

  it('ModelRegistry.preload avec concurrence bornée complète sans erreur', async () => {
    const registry = new ModelRegistry();
    await expect(
      registry.preload(['nature_oak_tree', 'nature_rock', 'nature_grass_1'], 2),
    ).resolves.toBeUndefined();
    registry.dispose();
  });

  it('updateTelegraphs compacte les télégraphes en place et conserve une résolution exacte', () => {
    const engine = new GameEngine();
    engine.startNewGame();
    const state = engine.state;
    const events: typeof state.enemies extends never ? never : Array<unknown> = [];

    const telegraphs = [
      {
        id: 't1',
        ownerId: 'trap_1',
        shape: 'circle' as const,
        x: 50,
        z: 50,
        angle: 0,
        radius: 2,
        elapsed: 0.9,
        duration: 1.0,
        damage: 10,
        color: '#ff3b30',
        resolved: false,
      },
      {
        id: 't2',
        ownerId: 'trap_2',
        shape: 'circle' as const,
        x: 60,
        z: 60,
        angle: 0,
        radius: 2,
        elapsed: 0.1,
        duration: 1.0,
        damage: 10,
        color: '#ff3b30',
        resolved: false,
      },
    ];

    const res = updateTelegraphs(telegraphs, state.enemies, state.player, 0.2, events as never);
    expect(res.resolvedCount).toBe(1);
    expect(telegraphs.length).toBe(1);
    expect(telegraphs[0].id).toBe('t2');
    expect(telegraphs[0].elapsed).toBeCloseTo(0.3, 5);
  });

  it('WeatherAudioController met à jour sans régression et produit des gains identiques à computeWeatherMix', () => {
    const mockParam = () => ({
      setValueAtTime: () => {},
      setTargetAtTime: () => {},
      cancelScheduledValues: () => {},
      exponentialRampToValueAtTime: () => {},
    });
    const mockCtx = {
      state: 'running',
      currentTime: 1.0,
      sampleRate: 44100,
      createBiquadFilter: () => ({
        type: 'lowpass',
        frequency: mockParam(),
        Q: mockParam(),
        connect: () => {},
        disconnect: () => {},
      }),
      createGain: () => ({
        gain: mockParam(),
        connect: () => {},
        disconnect: () => {},
      }),
    } as unknown as AudioContext;

    const bus = mockCtx.createGain();
    const ctrl = new WeatherAudioController(mockCtx, bus);

    const stormState = {
      inOverworld: true,
      stormIntensity: 0.9,
      fogIntensity: 0.2,
      rainIntensity: 0.85,
      windIntensity: 0.8,
      seaAgitation: 0.9,
      seaProximity: 1.0,
      shipSpeedRatio: 0.5,
      nightFactor: 0,
      isSailing: true,
      inCombat: false,
    };

    const expected = computeWeatherMix(stormState);
    expect(expected.birdsGain).toBe(0);
    expect(expected.rainGain).toBeGreaterThan(0.5);
    expect(expected.oceanGain).toBeGreaterThan(0.5);

    for (let i = 0; i < 120; i++) {
      ctrl.update(stormState, 0.05);
    }
    const status = ctrl.getStatus();
    expect(status.activeGains.rain).toBeCloseTo(expected.rainGain, 2);
    expect(status.activeGains.ocean).toBeCloseTo(expected.oceanGain, 2);
    expect(status.activeGains.birds).toBe(0);

    ctrl.dispose();
  });

  it('DioramaSSAOPass fonctionne à 50% de résolution avec filtrage bilinéaire et redimensionnement proportionnel', () => {
    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(45, 16 / 9, 0.1, 100);
    const pass = new DioramaSSAOPass(scene, camera, 320, 180);

    expect(pass.resolutionScale).toBe(0.5);
    expect(pass.usesBilateralBlur).toBe(true);
    expect(pass.getEffectiveResolution()).toEqual({ width: 160, height: 90 });
    expect(pass.blurRenderTarget.texture.magFilter).toBe(THREE.LinearFilter);
    expect(pass.blurRenderTarget.texture.minFilter).toBe(THREE.LinearFilter);
    expect(pass.blurMaterial.fragmentShader).toContain('tDepth');
    expect(pass.blurMaterial.fragmentShader).toContain('tNormal');
    expect(pass.blurMaterial.fragmentShader).toContain('uDirection');

    pass.setSize(1920, 1080);
    expect(pass.getEffectiveResolution()).toEqual({ width: 960, height: 540 });

    pass.dispose();
  });

  it('ModelRegistry active MeshoptDecoder et désactive uniquement castShadow sur les petits props au sol', () => {
    const registry = new ModelRegistry();
    expect(registry.hasMeshoptDecoder).toBe(true);
    expect(MODEL_CATALOG.nature_bush.castShadow).toBe(false);
    expect(MODEL_CATALOG.prop_cheese_1.castShadow).toBe(false);
    expect(MODEL_CATALOG.prop_cheese_2.castShadow).toBe(false);
    expect(MODEL_CATALOG.prop_cheese_3.castShadow).toBe(false);
    expect(MODEL_CATALOG.nature_grass_1.castShadow).toBe(false);
    expect(MODEL_CATALOG.nature_flower_1.castShadow).toBe(false);
    expect(MODEL_CATALOG.nature_mushroom_1.castShadow).toBe(false);
    // Préservation stricte des ombres sur bâtiments, arbres, donjons, personnages et boss
    expect(MODEL_CATALOG.building_inn.castShadow).not.toBe(false);
    expect(MODEL_CATALOG.nature_oak_tree.castShadow).not.toBe(false);
    expect(MODEL_CATALOG.dungeon_pillar.castShadow).not.toBe(false);
    expect(MODEL_CATALOG.char_boss_dragon.castShadow).not.toBe(false);
    registry.dispose();
  });

  it('TextureRegistry ignore le préchargement des spritesheets 2D obsolètes et expose collectLoadedTextures()', async () => {
    const registry = new TextureRegistry();
    const summary = await registry.loadAllHdAssets();

    expect(registry.isHdLoaded).toBe(true);
    // Avant optimisation, > 100 fichiers (dont ~38 Mo de spritesheets 2D ennemis/PNJ/props) étaient préchargés
    expect(summary.total).toBeLessThan(80);
    // collectLoadedTextures doit retourner un tableau valide prêt pour renderer.initTexture()
    const loaded = registry.collectLoadedTextures();
    expect(Array.isArray(loaded)).toBe(true);

    registry.dispose();
  });

  it('WorldRenderer met en cache l’overworld lors des visites de donjon, construit les chunks progressivement, batche les draw calls et gèle les statiques', () => {
    const makeTex = (): THREE.DataTexture =>
      new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1);
    const sharedTex = makeTex();
    const baseStub: Record<string, unknown> = {
      getOverworldPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getDungeonFloorPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getWallPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getHdTerrainBundle: () => null,
      getRevision: () => 1,
      resolveNpcClip: () => ({
        texture: sharedTex,
        cols: 1,
        rows: 1,
        frameCount: 1,
        fps: 8,
        mode: 'uv-grid' as const,
      }),
    };
    const stubTextures = new Proxy(baseStub, {
      get(target, prop: string) {
        if (prop in target) return target[prop];
        return () => sharedTex;
      },
    }) as unknown as TextureRegistry;

    const scene = new THREE.Scene();
    const worldRenderer = new WorldRenderer(scene, stubTextures);
    const engine = new GameEngine();
    engine.startNewGame();

    worldRenderer.loadZone('overworld', engine.state);
    const initialGroup = scene.getObjectByName('Zone_overworld');
    expect(initialGroup).toBeTruthy();

    const diagInitial = worldRenderer.getPerfDiagnostics();
    // Les îles distantes doivent être mises en file progressive (time-slicing)
    expect(diagInitial.pendingChunks).toBeGreaterThan(0);
    expect(diagInitial.staticFrozenCount).toBeGreaterThan(0);
    expect(diagInitial.overworldCached).toBe(false);

    // Lampadaires instanciés en 3 draw calls + ombres statiques en 1 draw call
    expect(initialGroup?.getObjectByName('OverworldLamppostPlinths')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('OverworldLamppostFrames')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('OverworldLamppostBulbs')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('ZoneStaticShadows')).toBeInstanceOf(
      THREE.InstancedMesh,
    );

    // Le drainage progressif termine les chunks distants proprement
    worldRenderer.flushPendingChunks();
    expect(worldRenderer.getPerfDiagnostics().pendingChunks).toBe(0);

    // Vérifie la consolidation GPU Instancing (portails, flammes, panneaux, pools globaux)
    expect(initialGroup?.getObjectByName('OverworldPortalArches')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('OverworldBonfireFlames')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('OverworldSignposts')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(initialGroup?.getObjectByName('OverworldPool_nature_oak_tree_p0')).toBeInstanceOf(
      THREE.InstancedMesh,
    );

    // Vérifie la réduction drastique du nombre total de meshes dans l'archipel (502 -> <= 125)
    let overworldMeshCount = 0;
    initialGroup?.traverse((obj) => {
      if ((obj as THREE.Mesh).isMesh) overworldMeshCount += 1;
    });
    expect(overworldMeshCount).toBeLessThanOrEqual(125);

    // Après update(), le culling des îles hors-écran ramène les meshes visibles actifs <= 110 (contre 497 avant)
    worldRenderer.update(engine.state, 0.016);
    let visibleOverworldMeshes = 0;
    initialGroup?.traverseVisible((obj) => {
      if ((obj as THREE.Mesh).isMesh) visibleOverworldMeshes += 1;
    });
    expect(visibleOverworldMeshes).toBeLessThanOrEqual(110);

    // Vérifie que refresh3DModels sur l'overworld ne détruit PAS Zone_overworld et utilise le time-slicing
    worldRenderer.refresh3DModels(engine.state);
    expect(scene.getObjectByName('Zone_overworld')).toBe(initialGroup);
    expect(worldRenderer.getPerfDiagnostics().pendingModelRefreshes).toBeGreaterThan(0);
    worldRenderer.flushPendingChunks();
    expect(worldRenderer.getPerfDiagnostics().pendingModelRefreshes).toBe(0);

    // Vérifie que les lampadaires statiques sont gelés (matrixAutoUpdate === false)
    const lampPlinths = initialGroup?.getObjectByName('OverworldLamppostPlinths');
    expect(lampPlinths?.matrixAutoUpdate).toBe(false);

    // Entrée en donjon : l'overworld est caché (visible = false) et mis en cache sans destruction
    engine.loadZone('dungeon_ghost_cave', { x: 0, z: 18 }, true);
    worldRenderer.loadZone('dungeon_ghost_cave', engine.state);

    expect(initialGroup?.visible).toBe(false);
    expect(worldRenderer.getPerfDiagnostics().overworldCached).toBe(true);

    // Les murs, colliers et flammes de torches du donjon doivent être fusionnés/instanciés
    const dungeonGroup = scene.getObjectByName('Zone_dungeon_ghost_cave');
    expect(dungeonGroup?.getObjectByName('DungeonWallsSides')).toBeInstanceOf(THREE.Mesh);
    expect(dungeonGroup?.getObjectByName('DungeonWallsTops')).toBeInstanceOf(THREE.Mesh);
    expect(dungeonGroup?.getObjectByName('DungeonPillarCollars')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(dungeonGroup?.getObjectByName('DungeonTorchFlames')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(dungeonGroup?.getObjectByName('RatKingRoomCheese_prop_cheese_1_p0')).toBeInstanceOf(
      THREE.InstancedMesh,
    );
    expect(dungeonGroup?.getObjectByName('CaveMushrooms_nature_mushroom_1_p0')).toBeInstanceOf(
      THREE.InstancedMesh,
    );

    // Retour dans l'overworld : restauration instantanée du même groupe sans reconstruction
    engine.loadZone('overworld', { x: 0, z: 24 }, true);
    worldRenderer.loadZone('overworld', engine.state);

    const restoredGroup = scene.getObjectByName('Zone_overworld');
    expect(restoredGroup).toBe(initialGroup);
    expect(restoredGroup?.visible).toBe(true);
    expect(worldRenderer.getPerfDiagnostics().overworldCacheHits).toBe(1);

    worldRenderer.dispose();
    sharedTex.dispose();
  });

  it('Passe 3 — Culling frustum 2.5D des ennemis avec hystérésis, pré-instanciation progressive et protection des boss', () => {
    const scene = new THREE.Scene();
    const texReg = new TextureRegistry();
    const er = new EntityRenderer(scene, texReg);
    const engine = new GameEngine();
    engine.startNewGame();
    const state = engine.state;
    state.dialogue.active = false;
    state.player.x = 0;
    state.player.z = 22;

    // Frame 1 au village : seuls les ennemis proches dans le frustum sont visibles,
    // tandis que la pré-instanciation hors-écran est plafonnée (<= 2 ennemis/frame)
    er.update(state, 1 / 60);
    const enemiesMap = (er as unknown as { enemies: Map<string, { root: THREE.Group; isCulled: boolean; hasEmbeddedClips: boolean }> }).enemies;
    let visibleAtVillage = 0;
    for (const vis of enemiesMap.values()) {
      expect(typeof vis.hasEmbeddedClips).toBe('boolean');
      if (vis.root.visible) visibleAtVillage++;
    }
    expect(visibleAtVillage).toBeLessThanOrEqual(15);
    expect(enemiesMap.size).toBeLessThan(state.enemies.length);

    // Vérifie l'hystérésis (+2.5 u) : un ennemi juste au bord du frustum (+15.5 u au sud) reste visible avant de sortir au-delà de +18 u
    const testEnemy = state.enemies[0];
    testEnemy.x = state.player.x;
    testEnemy.z = state.player.z + 14.0; // Dans le frustum (maxDz = 14.5 + pad)
    er.update(state, 1 / 60);
    const testVis = enemiesMap.get(testEnemy.id);
    expect(testVis).toBeDefined();
    expect(testVis?.isCulled).toBe(false);
    expect(testVis?.root.visible).toBe(true);

    // Déplacement dans la bande d'hystérésis (+16.8 u, entre 16.0 et 18.5) : reste visible grâce à hyst = 2.5
    testEnemy.z = state.player.z + 16.8;
    er.update(state, 1 / 60);
    expect(testVis?.isCulled).toBe(false);
    expect(testVis?.root.visible).toBe(true);

    // Au-delà de la bande d'hystérésis (+20.5 u) : cullé proprement
    testEnemy.z = state.player.z + 20.5;
    er.update(state, 1 / 60);
    expect(testVis?.isCulled).toBe(true);
    expect(testVis?.root.visible).toBe(false);

    er.dispose();
    texReg.dispose();
  });

  it('Passe 3 — Réutilisation des conteneurs de sortie (zéro allocation) et élagage des os THREE.Bone par DioramaSSAOPass', () => {
    const outVec = { x: 0, z: 0 };
    expect(clampToIsland(10, 12, 1.8, outVec)).toBe(outVec);
    expect(normalize(3, 4, outVec)).toBe(outVec);
    expect(outVec.x).toBeCloseTo(0.6, 5);
    expect(outVec.z).toBeCloseTo(0.8, 5);

    const rect = { minX: -5, maxX: 5, minZ: -5, maxZ: 5 };
    expect(resolveCircleAABB(5.2, 0, 0.5, rect, outVec)).toBe(outVec);

    const socketsOut = createHeroFrameSockets();
    expect(sampleHeroFrameSockets('walk', 2, 8, { blocking: false, facingSign: 1 }, socketsOut)).toBe(
      socketsOut,
    );

    const earOut = { leftRotZ: 0, rightRotZ: 0, leftScaleY: 1, rightScaleY: 1, visibility: 1 };
    expect(solveHeroEarPose(1.5, 'idle', undefined, earOut)).toBe(earOut);

    // Vérifie que DioramaSSAOPass.overrideVisibility ignore les sous-arbres THREE.Bone
    const scene = new THREE.Scene();
    const cam = new THREE.PerspectiveCamera(45, 16 / 9, 0.1, 100);
    const rootBone = new THREE.Bone();
    const childMeshUnderBone = new THREE.Mesh(
      new THREE.BoxGeometry(1, 1, 1),
      new THREE.MeshBasicMaterial({ transparent: true, opacity: 0.5 }),
    );
    rootBone.add(childMeshUnderBone);
    scene.add(rootBone);

    const pass = new DioramaSSAOPass(scene, cam, 320, 180);
    pass.overrideVisibility();
    // Comme rootBone est un THREE.Bone, son sous-arbre est élagué sans être parcouru
    expect(childMeshUnderBone.visible).toBe(true);
    pass.restoreVisibility();
    pass.dispose();
  });

  it('Passe 4 (Correction 1) — Plafonne strictement les instanciations par frame, priorise les menaces immédiates et conserve le cache inter-zones', () => {
    const scene = new THREE.Scene();
    const texReg = new TextureRegistry();
    const cam = new THREE.PerspectiveCamera(38, 16 / 9, 0.5, 450);
    const er = new EntityRenderer(scene, texReg, cam);
    const engine = new GameEngine();
    engine.startNewGame();
    const state = engine.state;
    state.dialogue.active = false;
    state.player.x = 0;
    state.player.z = 0;

    // Place 12 ennemis non-boss dans le frustum autour du joueur, dont un attaquant (windup) à 8 u
    const nonBosses = state.enemies.filter((e) => !e.isBoss).slice(0, 12);
    for (let i = 0; i < nonBosses.length; i++) {
      nonBosses[i].x = (i % 4) * 2 - 3;
      nonBosses[i].z = -Math.floor(i / 4) * 2 - 2;
      nonBosses[i].state = 'idle';
      nonBosses[i].aggroed = false;
    }
    const threatEnemy = nonBosses[11];
    threatEnemy.x = 4;
    threatEnemy.z = -6;
    threatEnemy.state = 'windup';
    threatEnemy.stateTimer = 0.4;

    // Place le reste des ennemis loin hors rayon pour isoler ces 12 candidats
    for (const e of state.enemies) {
      if (!nonBosses.includes(e) && !e.isBoss) {
        e.x = 300;
        e.z = 300;
      }
    }

    // Frame 1 : le plafond de 4 instanciations non-boss est respecté et la menace en windup est instanciée dès la frame 1
    er.update(state, 1 / 60);
    const enemiesMap = (
      er as unknown as {
        enemies: Map<string, { root: THREE.Group; isCulled: boolean }>;
      }
    ).enemies;
    expect(er.getLastFrameInstantiationCount()).toBeLessThanOrEqual(4);
    expect(enemiesMap.has(threatEnemy.id)).toBe(true);
    expect(enemiesMap.get(threatEnemy.id)?.root.visible).toBe(true);

    // Frame 2 et Frame 3 : étalement progressif des 8 ennemis restants (4 par frame)
    er.update(state, 1 / 60);
    expect(er.getLastFrameInstantiationCount()).toBeLessThanOrEqual(4);
    er.update(state, 1 / 60);
    expect(er.getLastFrameInstantiationCount()).toBeLessThanOrEqual(4);
    for (const e of nonBosses) {
      expect(enemiesMap.has(e.id)).toBe(true);
    }

    // Simulation d'un aller-retour Donjon -> Overworld via clear() : 0 réinstanciation au retour
    er.clear();
    er.update(state, 1 / 60);
    expect(er.getLastFrameInstantiationCount()).toBe(0);
    for (const e of nonBosses) {
      expect(enemiesMap.has(e.id)).toBe(true);
    }

    er.dispose();
    texReg.dispose();
  });

  it('Passe 4 (Correction 2) — Adapte la limite horizontale du frustum à camera.aspect en 16:9, 21:9 et 32:9 sans masquer un ennemi visible', () => {
    const scene = new THREE.Scene();
    const texReg = new TextureRegistry();
    const cam = new THREE.PerspectiveCamera(38, 16 / 9, 0.5, 450);
    const er = new EntityRenderer(scene, texReg, cam);
    const engine = new GameEngine();
    engine.startNewGame();
    const state = engine.state;
    state.dialogue.active = false;
    state.player.x = 0;
    state.player.z = 0;

    const bounds16x9 = er.getFrustumBoundsAt(0, 1, 0.8);
    cam.aspect = 21 / 9;
    const bounds21x9 = er.getFrustumBoundsAt(0, 1, 0.8);
    cam.aspect = 32 / 9;
    const bounds32x9 = er.getFrustumBoundsAt(0, 1, 0.8);

    expect(bounds21x9.maxAbsDx).toBeGreaterThan(bounds16x9.maxAbsDx + 4.0);
    expect(bounds32x9.maxAbsDx).toBeGreaterThan(bounds21x9.maxAbsDx + 9.5);
    // Le culling Nord/Sud reste strictement identique
    expect(bounds32x9.minDz).toBeCloseTo(bounds16x9.minDz, 5);
    expect(bounds32x9.maxDz).toBeCloseTo(bounds16x9.maxDz, 5);

    const testEnemy = state.enemies.find((e) => !e.isBoss)!;
    for (const e of state.enemies) {
      if (e.id !== testEnemy.id) {
        e.x = 300;
        e.z = 300;
      }
    }

    // Position latérale dx = 31 u, dz = -4 u : hors-champ en 16:9, mais visible à l'écran en 32:9
    testEnemy.x = 31;
    testEnemy.z = -4;

    cam.aspect = 16 / 9;
    er.update(state, 1 / 60);
    const enemiesMap = (
      er as unknown as {
        enemies: Map<string, { root: THREE.Group; isCulled: boolean }>;
      }
    ).enemies;
    expect(enemiesMap.get(testEnemy.id)?.root.visible ?? false).toBe(false);

    // Passage en 32:9 : l'ennemi à dx = 31 u est dans le frustum 32:9 et doit être affiché
    cam.aspect = 32 / 9;
    er.update(state, 1 / 60);
    const vis32 = enemiesMap.get(testEnemy.id);
    expect(vis32).toBeDefined();
    expect(vis32?.isCulled).toBe(false);
    expect(vis32?.root.visible).toBe(true);

    er.dispose();
    texReg.dispose();
  });

  it('Passe 4 (Correction 3) — Active castShadow et receiveShadow sur RatKingRoomCheese_* et CaveMushrooms_* dans dungeon_ghost_cave', () => {
    const sharedTex = new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1);
    const baseStub: Record<string, unknown> = {
      getOverworldPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getDungeonFloorPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getWallPbrTextures: () => ({
        map: sharedTex,
        normalMap: sharedTex,
        roughnessMap: sharedTex,
      }),
      getHdTerrainBundle: () => null,
      getRevision: () => 1,
      resolveNpcClip: () => ({
        texture: sharedTex,
        cols: 1,
        rows: 1,
        frameCount: 1,
        fps: 8,
        mode: 'uv-grid' as const,
      }),
    };
    const stubTextures = new Proxy(baseStub, {
      get(target, prop: string) {
        if (prop in target) return target[prop];
        return () => sharedTex;
      },
    }) as unknown as TextureRegistry;

    const scene = new THREE.Scene();
    const wr = new WorldRenderer(scene, stubTextures);
    const engine = new GameEngine();
    engine.startNewGame();

    wr.loadZone('dungeon_ghost_cave', engine.state);

    const cheeseMeshes: THREE.InstancedMesh[] = [];
    const mushroomMeshes: THREE.InstancedMesh[] = [];
    scene.traverse((obj) => {
      if (obj instanceof THREE.InstancedMesh) {
        if (obj.name.startsWith('RatKingRoomCheese_')) {
          cheeseMeshes.push(obj);
        } else if (obj.name.startsWith('CaveMushrooms_')) {
          mushroomMeshes.push(obj);
        }
      }
    });

    expect(cheeseMeshes.length).toBeGreaterThan(0);
    expect(mushroomMeshes.length).toBeGreaterThan(0);
    for (const mesh of cheeseMeshes) {
      expect(mesh.castShadow).toBe(true);
      expect(mesh.receiveShadow).toBe(true);
    }
    for (const mesh of mushroomMeshes) {
      expect(mesh.castShadow).toBe(true);
      expect(mesh.receiveShadow).toBe(true);
    }

    wr.dispose();
    sharedTex.dispose();
  });

  it('Passe 4 (Correction 4) — Synchronise la phase des animations hors écran avec stateTimer à l entrée du frustum', () => {
    const scene = new THREE.Scene();
    const texReg = new TextureRegistry();
    const cam = new THREE.PerspectiveCamera(38, 16 / 9, 0.5, 450);
    const er = new EntityRenderer(scene, texReg, cam);
    const engine = new GameEngine();
    engine.startNewGame();
    const state = engine.state;
    state.dialogue.active = false;
    state.player.x = 0;
    state.player.z = 0;

    const enemy = state.enemies.find((e) => e.typeId === 'fishbone_skeleton')!;
    expect(enemy).toBeDefined();
    for (const e of state.enemies) {
      if (e.id !== enemy.id) {
        e.x = 300;
        e.z = 300;
      }
    }

    // 1. L'ennemi est pré-instancié hors frustum (à dz = -31 u, dans le rayon de 44 u mais hors frustum minDz = -27.3 u)
    enemy.x = 0;
    enemy.z = -31;
    enemy.state = 'idle';
    er.update(state, 1 / 60);

    const enemiesMap = (
      er as unknown as {
        enemies: Map<
          string,
          {
            root: THREE.Group;
            modelRoot: THREE.Object3D;
            isCulled: boolean;
            mixer: THREE.AnimationMixer | null;
            clipsByState: Record<string, THREE.AnimationClip>;
            hasEmbeddedClips: boolean;
            activeAction: THREE.AnimationAction | null;
            activeState: string;
          }
        >;
      }
    ).enemies;
    const vis = enemiesMap.get(enemy.id)!;
    expect(vis).toBeDefined();
    expect(vis.isCulled).toBe(true);

    // Attache un AnimationMixer squelettique et des clips de 1.2 s pour valider la synchronisation hors-navigateur
    const makeClip = (name: string, duration = 1.2) =>
      new THREE.AnimationClip(name, duration, [
        new THREE.NumberKeyframeTrack(
          '.position[y]',
          [0, duration],
          [0, 1],
        ),
      ]);
    const mixer = new THREE.AnimationMixer(vis.modelRoot);
    vis.mixer = mixer;
    vis.clipsByState = {
      idle: makeClip('idle', 1.0),
      move: makeClip('move', 0.8),
      windup: makeClip('windup', 1.2),
      attack: makeClip('attack', 1.2),
      hurt: makeClip('hurt', 0.6),
      death: makeClip('death', 1.5),
    };
    vis.hasEmbeddedClips = true;
    vis.activeAction = mixer.clipAction(vis.clipsByState.idle);
    vis.activeAction.play();

    // 2. Hors écran, l'ennemi déclenche une attaque (recoverDuration = 0.50 s pour fishbone_throw) et 50 % du temps s'écoule hors écran
    enemy.state = 'recover';
    enemy.activePatternId = 'fishbone_throw';
    enemy.stateTimer = 0.25; // 50 % de 0.50 s déjà écoulés hors écran
    er.update(state, 1 / 60);
    expect(vis.isCulled).toBe(true);
    // Tant qu'il est hors écran, l'AnimationMixer n'a pas été avancé
    expect(vis.activeState).toBe('idle');

    // 3. L'ennemi entre dans le frustum à 50 % de son attaque : l'AnimationAction doit être calée directement à 50 % du clip (0.60 s / 1.20 s) sans fondu croisé résiduel
    enemy.z = -10;
    er.update(state, 1 / 60);
    expect(vis.isCulled).toBe(false);
    expect(vis.activeState).toBe('attack');
    const action = vis.activeAction!;
    expect(action).not.toBeNull();
    expect(action.getEffectiveWeight()).toBeCloseTo(1.0, 5);
    const clipDur = action.getClip().duration;
    expect(action.time / clipDur).toBeCloseTo(0.5, 2);

    // 4. Vérifie également le ralentissement de givre (chill) et la synchronisation en windup (75 % écoulés hors écran)
    enemy.z = -31;
    er.update(state, 1 / 60);
    expect(vis.isCulled).toBe(true);

    enemy.state = 'windup';
    enemy.activePatternId = 'fishbone_throw'; // windupDuration = 0.80 s dans enemiesData.ts
    enemy.stateTimer = 0.8 * 0.25; // 75 % déjà écoulés hors écran
    enemy.slowTimer = 2.0; // Ralenti par le givre
    enemy.z = -10;
    er.update(state, 1 / 60);

    expect(vis.isCulled).toBe(false);
    expect(vis.activeState).toBe('windup');
    expect(vis.activeAction!.time / vis.activeAction!.getClip().duration).toBeCloseTo(0.75, 2);
    expect(vis.activeAction!.timeScale).toBeCloseTo(0.55, 3);

    er.dispose();
    texReg.dispose();
  });
});



