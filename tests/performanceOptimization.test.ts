import * as THREE from 'three';
import { describe, expect, it } from 'vitest';
import { TextureRegistry } from '../src/art/textureRegistry';
import { computeWeatherMix, WeatherAudioController } from '../src/audio/weatherAudio';
import { updateTelegraphs } from '../src/game/enemyAI';
import { GameEngine } from '../src/game/gameEngine';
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
    expect(pass.getEffectiveResolution()).toEqual({ width: 160, height: 90 });
    expect(pass.blurRenderTarget.texture.magFilter).toBe(THREE.LinearFilter);
    expect(pass.blurRenderTarget.texture.minFilter).toBe(THREE.LinearFilter);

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

    // Vérifie que les lampadaires statiques sont gelés (matrixAutoUpdate === false)
    const lampPlinths = initialGroup?.getObjectByName('OverworldLamppostPlinths');
    expect(lampPlinths?.matrixAutoUpdate).toBe(false);

    // Entrée en donjon : l'overworld est caché (visible = false) et mis en cache sans destruction
    engine.loadZone('dungeon_ghost_cave', { x: 0, z: 18 }, true);
    worldRenderer.loadZone('dungeon_ghost_cave', engine.state);

    expect(initialGroup?.visible).toBe(false);
    expect(worldRenderer.getPerfDiagnostics().overworldCached).toBe(true);

    // Les murs et colliers du donjon doivent être fusionnés/instanciés
    const dungeonGroup = scene.getObjectByName('Zone_dungeon_ghost_cave');
    expect(dungeonGroup?.getObjectByName('DungeonWallsSides')).toBeInstanceOf(THREE.Mesh);
    expect(dungeonGroup?.getObjectByName('DungeonWallsTops')).toBeInstanceOf(THREE.Mesh);
    expect(dungeonGroup?.getObjectByName('DungeonPillarCollars')).toBeInstanceOf(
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
});

