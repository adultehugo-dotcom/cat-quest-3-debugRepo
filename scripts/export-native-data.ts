import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import {
  BESTIARY_ENTRIES,
  BESTIARY_ORDER,
  ENEMY_MATERIAL_LABELS,
  STATUS_DISPLAY_LABELS,
} from '../src/data/bestiaryData';
import { DUNGEONS, DUNGEON_PILLAR_RADIUS } from '../src/data/dungeonsData';
import { ENEMIES } from '../src/data/enemiesData';
import {
  EQUIPMENT_LIST,
  MYSTERY_CHEST_WEIGHTS,
  WEAPON_COMBAT_PROFILES,
  WEAPON_FAMILY_LABELS,
} from '../src/data/equipmentData';
import {
  BOSS_DRAGON_PHASE2_DIALOGUE,
  INN_REST_MESSAGE,
  INTRO_DIALOGUE,
  MAYOR_DIALOGUES,
  QUEST_LIST,
  SEALED_DRAGON_LAIR_DIALOGUE,
  VICTORY_DIALOGUE,
} from '../src/data/questsData';
import { SPELL_LIST, SPELL_ORDER } from '../src/data/spellsData';
import {
  OVERWORLD_DATA,
  OVERWORLD_HALF_SIZE,
  OVERWORLD_ROADS,
  VILLAGE_SAFE_ZONE,
} from '../src/data/worldData';
import {
  ALL_NEW_ISLANDS,
  NEW_ISLANDS,
  NEW_ISLAND_LABELS,
} from '../src/data/worldIslands';
import {
  ALL_ISLAND_IDS,
  ISLAND_COAST_PROFILES,
} from '../src/game/shorelineNavigation';
import {
  AUDIO_MUSIC_TRACKS,
  AUDIO_SFX_GROUPS,
  AUDIO_WEATHER_TRACKS,
  LEGACY_SFX_TO_GROUP,
} from '../src/audio/audioManifest';
import {
  HD_CHARACTER_FILES,
  HD_EQUIPMENT_FILES,
  HD_PROP_FILES,
  HD_SURFACE_FILES,
  HERO_ANIM_CLIPS,
  TARGET_ANIMATION_FPS,
} from '../src/art/hdAssets';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const ROOT = path.resolve(__dirname, '..');
const OUT_DIR = path.join(ROOT, 'native', 'Felingard.Godot', 'data');

fs.mkdirSync(OUT_DIR, { recursive: true });

function writeJson(filename: string, data: unknown): void {
  const fullPath = path.join(OUT_DIR, filename);
  fs.writeFileSync(fullPath, JSON.stringify(data, null, 2) + '\n', 'utf-8');
  console.log(`[export-native-data] Wrote ${path.relative(ROOT, fullPath)}`);
}

function scanAssets(relBase: string): string[] {
  const baseDir = path.join(ROOT, 'public', relBase);
  if (!fs.existsSync(baseDir)) return [];
  const results: string[] = [];
  function walk(dir: string): void {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        walk(full);
      } else {
        results.push(path.relative(path.join(ROOT, 'public'), full).replace(/\\/g, '/'));
      }
    }
  }
  walk(baseDir);
  return results.sort();
}

writeJson('overworld.json', {
  halfSize: OVERWORLD_HALF_SIZE,
  villageSafeZone: VILLAGE_SAFE_ZONE,
  roads: OVERWORLD_ROADS,
  overworld: OVERWORLD_DATA,
});

writeJson('islands.json', {
  allIslandIds: ALL_ISLAND_IDS,
  newIslandIds: ALL_NEW_ISLANDS,
  coastProfiles: ISLAND_COAST_PROFILES,
  newIslands: NEW_ISLANDS,
  newIslandLabels: NEW_ISLAND_LABELS,
});

writeJson('dungeons.json', {
  pillarRadius: DUNGEON_PILLAR_RADIUS,
  dungeons: DUNGEONS,
});

writeJson('enemies.json', {
  enemies: ENEMIES,
});

writeJson('equipment.json', {
  mysteryChestWeights: MYSTERY_CHEST_WEIGHTS,
  weaponFamilyLabels: WEAPON_FAMILY_LABELS,
  weaponCombatProfiles: WEAPON_COMBAT_PROFILES,
  items: EQUIPMENT_LIST,
});

writeJson('spells.json', {
  order: SPELL_ORDER,
  spells: SPELL_LIST,
});

writeJson('quests.json', {
  quests: QUEST_LIST,
  dialogues: {
    intro: INTRO_DIALOGUE,
    mayor: MAYOR_DIALOGUES,
    sealedDragonLair: SEALED_DRAGON_LAIR_DIALOGUE,
    bossDragonPhase2: BOSS_DRAGON_PHASE2_DIALOGUE,
    victory: VICTORY_DIALOGUE,
    innRestMessage: INN_REST_MESSAGE,
  },
});

writeJson('bestiary.json', {
  order: BESTIARY_ORDER,
  enemyMaterialLabels: ENEMY_MATERIAL_LABELS,
  statusDisplayLabels: STATUS_DISPLAY_LABELS,
  entries: BESTIARY_ENTRIES,
});

writeJson('audio_manifest.json', {
  musicTracks: AUDIO_MUSIC_TRACKS,
  weatherTracks: AUDIO_WEATHER_TRACKS,
  sfxGroups: AUDIO_SFX_GROUPS,
  legacySfxToGroup: LEGACY_SFX_TO_GROUP,
});

writeJson('assets_manifest.json', {
  targetAnimationFps: TARGET_ANIMATION_FPS,
  heroAnimClips: HERO_ANIM_CLIPS,
  hdCharacterFiles: HD_CHARACTER_FILES,
  hdEquipmentFiles: HD_EQUIPMENT_FILES,
  hdPropFiles: HD_PROP_FILES,
  hdSurfaceFiles: HD_SURFACE_FILES,
  models3d: scanAssets('assets/models'),
  audioFiles: scanAssets('assets/audio'),
  spriteFiles: scanAssets('assets/sprites'),
  textureFiles: scanAssets('assets/textures'),
});

console.log('[export-native-data] All 10 native JSON data files exported successfully.');
