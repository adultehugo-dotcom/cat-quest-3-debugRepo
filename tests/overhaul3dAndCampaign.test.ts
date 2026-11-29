import { describe, expect, it } from 'vitest';

import { BESTIARY_ENTRIES, BESTIARY_ORDER } from '../src/data/bestiaryData';
import { DUNGEONS } from '../src/data/dungeonsData';
import { ENEMIES, ENEMY_LIST } from '../src/data/enemiesData';
import { QUESTS, QUEST_LIST } from '../src/data/questsData';
import { ALL_NEW_ISLANDS, NEW_ISLANDS } from '../src/data/worldIslands';
import {
  ALL_HERO_DIRECTIONS_8,
  getHeroDirectionDescriptor,
  resolveHeroDirection8,
  resolveHeroDirection8FromAngle,
} from '../src/game/heroDirection';
import { getXpToNextLevel } from '../src/game/progression';
import {
  DEFAULT_GAME_OPTIONS,
  normalizeGameOptions,
  validateSaveData,
} from '../src/game/saveSystem';
import { ALL_ISLAND_IDS } from '../src/game/shorelineNavigation';
import {
  SpatialHashGrid,
  getActiveChunksAround,
  resolveLodTier,
} from '../src/game/spatialHash';
import { MAX_PLAYER_LEVEL } from '../src/game/types';
import { MODEL_CATALOG } from '../src/render/modelRegistry';

interface MinimalNodeFs {
  existsSync(filePath: string): boolean;
  statSync(filePath: string): { size: number };
  readFileSync(filePath: string, encoding: 'utf8'): string;
  readdirSync(dirPath: string): string[];
}

interface MinimalNodePath {
  join(...segments: string[]): string;
}

async function loadNodeFs(): Promise<{
  fs: MinimalNodeFs;
  path: MinimalNodePath;
  rootDir: string;
}> {
  const fsMod = (await import(/* @vite-ignore */ 'node:' + 'fs')) as unknown as MinimalNodeFs;
  const pathMod = (await import(/* @vite-ignore */ 'node:' + 'path')) as unknown as MinimalNodePath;
  const proc = (globalThis as unknown as { process?: { cwd(): string } }).process;
  return {
    fs: fsMod,
    path: pathMod,
    rootDir: proc?.cwd() ?? '.',
  };
}

describe('Refonte 3D, Héros 2D 8 Directions, Campagne 45 min & Optimisations PC', () => {
  it('résout les 8 directions du Héros 2D avec vue de dos, hystérésis et ordre de couches', () => {
    expect(ALL_HERO_DIRECTIONS_8).toHaveLength(8);
    expect(resolveHeroDirection8FromAngle(0)).toBe('E');
    expect(resolveHeroDirection8FromAngle(Math.PI / 4)).toBe('SE');
    expect(resolveHeroDirection8FromAngle(Math.PI / 2)).toBe('S');
    expect(resolveHeroDirection8FromAngle((3 * Math.PI) / 4)).toBe('SW');
    expect(resolveHeroDirection8FromAngle(Math.PI)).toBe('W');
    expect(resolveHeroDirection8FromAngle((-3 * Math.PI) / 4)).toBe('NW');
    expect(resolveHeroDirection8FromAngle(-Math.PI / 2)).toBe('N');
    expect(resolveHeroDirection8FromAngle(-Math.PI / 4)).toBe('NE');

    // Vue de dos uniquement sur N, NE, NW
    expect(getHeroDirectionDescriptor('N').isBackView).toBe(true);
    expect(getHeroDirectionDescriptor('NE').isBackView).toBe(true);
    expect(getHeroDirectionDescriptor('NW').isBackView).toBe(true);
    expect(getHeroDirectionDescriptor('S').isBackView).toBe(false);
    expect(getHeroDirectionDescriptor('E').isBackView).toBe(false);

    // Ordre des couches : en vue de dos (N), la cape est dessinée APRES le corps (devant le dos)
    const southOrder = getHeroDirectionDescriptor('S').layerOrder;
    const northOrder = getHeroDirectionDescriptor('N').layerOrder;
    expect(southOrder.indexOf('cape')).toBeLessThan(southOrder.indexOf('body_armor'));
    expect(northOrder.indexOf('cape')).toBeGreaterThan(northOrder.indexOf('body_armor'));

    // Hystérésis : une petite perturbation de 4° autour de la frontière E/SE conserve la direction précédente
    const boundaryAngle = Math.PI / 8 + (4 * Math.PI) / 180;
    expect(resolveHeroDirection8FromAngle(boundaryAngle, 'E')).toBe('E');

    // Résolution depuis la vélocité
    expect(resolveHeroDirection8({ vx: 0, vz: -5 })).toBe('N');
    expect(resolveHeroDirection8({ vx: 5, vz: 5 })).toBe('SE');
  });

  it('gère le SpatialHashGrid, le streaming de chunks et les paliers LOD 3D', () => {
    const grid = new SpatialHashGrid<{ id: string; x: number; z: number; radius?: number }>(20);
    grid.insert({ id: 'a', x: 5, z: 5, radius: 1 });
    grid.insert({ id: 'b', x: 18, z: 12, radius: 1 });
    grid.insert({ id: 'c', x: 120, z: 120, radius: 1 });

    const near = grid.queryRadius(6, 6, 20);
    expect(near.map((e) => e.id).sort()).toEqual(['a', 'b']);

    // queryRect(minX, maxX, minZ, maxZ)
    const rect = grid.queryRect(-5, 25, -5, 25);
    expect(rect.map((e) => e.id).sort()).toEqual(['a', 'b']);

    expect(grid.remove('a')).toBe(true);
    expect(grid.queryRadius(6, 6, 5)).toHaveLength(0);

    const chunks = getActiveChunksAround(0, 0, 40, 1);
    expect(chunks).toHaveLength(9);

    const thresholds = { highMaxDist: 40, mediumMaxDist: 80, lowMaxDist: 130 };
    expect(resolveLodTier(10, 0, 0, 0, thresholds)).toBe('high');
    expect(resolveLodTier(55, 0, 0, 0, thresholds)).toBe('medium');
    expect(resolveLodTier(100, 0, 0, 0, thresholds)).toBe('low');
    expect(resolveLodTier(160, 0, 0, 0, thresholds)).toBe('culled');
  });

  it('garantit l’intégrité de la campagne 45 min : 8 îles, 6 donjons, 17 ennemis/boss, 13 quêtes, niveaux 1-20', () => {
    expect(ALL_ISLAND_IDS).toHaveLength(8);
    expect(ALL_NEW_ISLANDS).toHaveLength(7);
    expect(NEW_ISLANDS.desert).toBeDefined();
    expect(NEW_ISLANDS.volcanic).toBeDefined();

    const dungeonList = Object.values(DUNGEONS);
    expect(dungeonList).toHaveLength(6);
    for (const d of dungeonList) {
      expect(d).toBeDefined();
      expect(d.spawns.length).toBeGreaterThan(0);
      expect(d.chests.length).toBeGreaterThan(0);
    }

    expect(ENEMY_LIST).toHaveLength(17);
    expect(BESTIARY_ORDER).toHaveLength(17);
    for (const id of BESTIARY_ORDER) {
      expect(ENEMIES[id]).toBeDefined();
      expect(BESTIARY_ENTRIES[id]).toBeDefined();
      expect(BESTIARY_ENTRIES[id].portraitPath.startsWith('./assets/')).toBe(true);
    }

    expect(QUEST_LIST).toHaveLength(13);
    for (const q of QUEST_LIST) {
      expect(QUESTS[q.id]).toBeDefined();
    }

    expect(MAX_PLAYER_LEVEL).toBe(20);
    expect(getXpToNextLevel(1)).toBeGreaterThan(0);
    expect(getXpToNextLevel(19)).toBeGreaterThan(getXpToNextLevel(10));
  });

  it('normalise les options graphiques PC et préserve la rétrocompatibilité sauvegarde v1/v2 → v3', () => {
    expect(DEFAULT_GAME_OPTIONS.graphicsQuality).toBe('ultra');
    expect(DEFAULT_GAME_OPTIONS.bloomEnabled).toBe(true);
    expect(DEFAULT_GAME_OPTIONS.ssaoEnabled).toBe(true);
    expect(DEFAULT_GAME_OPTIONS.tiltShiftEnabled).toBe(true);
    expect(DEFAULT_GAME_OPTIONS.particleDensity).toBe(1);

    const normalized = normalizeGameOptions({
      graphicsQuality: 'high',
      bloomEnabled: false,
      particleDensity: 1.9,
    });
    expect(normalized.graphicsQuality).toBe('high');
    expect(normalized.bloomEnabled).toBe(false);
    expect(normalized.ssaoEnabled).toBe(true);
    expect(normalized.particleDensity).toBe(1.5);

    const invalidSave = validateSaveData({ version: 99 });
    expect(invalidSave).toBeNull();
  });

  it('vérifie que tous les modèles 3D .glb du catalogue existent sur disque avec des chemins relatifs ./assets/', async () => {
    const { fs, path, rootDir } = await loadNodeFs();
    const entries = Object.entries(MODEL_CATALOG);
    expect(entries.length).toBeGreaterThanOrEqual(50);
    for (const [id, spec] of entries) {
      if (spec.path === null) {
        expect(
          typeof spec.externalDropInFile === 'string' && spec.externalDropInFile.endsWith('.glb'),
          `${id} sans chemin local doit déclarer un externalDropInFile .glb`,
        ).toBe(true);
        continue;
      }
      expect(spec.path.startsWith('./assets/models/'), `${id} doit utiliser un chemin relatif ./assets/models/`).toBe(true);
      expect(spec.path.endsWith('.glb'), `${id} doit pointer vers un .glb`).toBe(true);
      const diskPath = path.join(rootDir, 'public', spec.path.slice(2));
      expect(fs.existsSync(diskPath), `Fichier 3D manquant sur disque: ${diskPath}`).toBe(true);
      expect(fs.statSync(diskPath).size, `Fichier 3D vide: ${diskPath}`).toBeGreaterThan(100);
    }
  });

  it('préserve la frontière de simulation pure (0 import Three.js ou DOM dans src/game/* et src/data/*)', async () => {
    const { fs, path, rootDir } = await loadNodeFs();
    const folders = [path.join(rootDir, 'src/game'), path.join(rootDir, 'src/data')];
    for (const folder of folders) {
      for (const file of fs.readdirSync(folder)) {
        if (!file.endsWith('.ts') || file === 'input.ts') continue;
        const content = fs.readFileSync(path.join(folder, file), 'utf8');
        expect(content, `${file} ne doit pas importer three`).not.toMatch(/from\s+['"]three['"]/);
        expect(content, `${file} ne doit pas référencer document.`).not.toMatch(/\bdocument\./);
      }
    }
  });
});
