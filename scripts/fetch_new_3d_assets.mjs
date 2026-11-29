import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const ROOT = path.resolve(__dirname, '..');
const MODELS_DIR = path.join(ROOT, 'public', 'assets', 'models');

const QUATERNIUS_BASE =
  'https://raw.githubusercontent.com/trebeljahr/quaternius-showcase/main/public/glb';
const KAYKIT_DUNGEON_BASE =
  'https://raw.githubusercontent.com/KayKit-Game-Assets/KayKit-Dungeon-Remastered-1.0/main/addons/kaykit_dungeon_remastered/Assets/gltf';
const KAYKIT_SKEL_BASE =
  'https://raw.githubusercontent.com/KayKit-Game-Assets/KayKit-Character-Pack-Skeletons-1.0/main/addons/kaykit_character_pack_skeletons';
const KAYKIT_FOOD_BASE =
  'https://raw.githubusercontent.com/KayKit-Game-Assets/KayKit-Restaurant-Bits-1.0/main/addons/kaykit_restaurant_bits/Assets/gltf';

function ensureDir(dir) {
  fs.mkdirSync(dir, { recursive: true });
}

async function fetchBuffer(url) {
  const res = await fetch(url);
  if (!res.ok) {
    throw new Error(`HTTP ${res.status} for ${url}`);
  }
  return Buffer.from(await res.arrayBuffer());
}

async function downloadGlb(url, relDest) {
  const dest = path.join(MODELS_DIR, relDest);
  ensureDir(path.dirname(dest));
  const buf = await fetchBuffer(url);
  if (buf.length < 20 || buf.toString('ascii', 0, 4) !== 'glTF') {
    throw new Error(`Invalid GLB header for ${url} (${buf.length} bytes)`);
  }
  fs.writeFileSync(dest, buf);
  console.log(`[ok] ${relDest} (${(buf.length / 1024).toFixed(1)} KB)`);
}

function pad4(buf, padByte = 0x00) {
  const rem = buf.length % 4;
  if (rem === 0) return buf;
  return Buffer.concat([buf, Buffer.alloc(4 - rem, padByte)]);
}

/**
 * Packs a remote glTF (.gltf + .bin + external .png textures) into a single
 * self-contained glTF 2.0 binary (.glb) file.
 */
async function packRemoteGltfToGlb(baseUrl, gltfFilename, relDest) {
  const dest = path.join(MODELS_DIR, relDest);
  ensureDir(path.dirname(dest));

  const gltfBuf = await fetchBuffer(`${baseUrl}/${gltfFilename}`);
  const gltf = JSON.parse(gltfBuf.toString('utf8'));

  const chunks = [];
  let totalBinLen = 0;

  // 1) Collect all existing buffers
  const bufferOffsets = [];
  for (const b of gltf.buffers ?? []) {
    const binBuf = await fetchBuffer(`${baseUrl}/${b.uri}`);
    const aligned = pad4(binBuf, 0x00);
    bufferOffsets.push({ offset: totalBinLen, length: binBuf.length });
    chunks.push(aligned);
    totalBinLen += aligned.length;
  }

  // Adjust bufferViews if there were multiple buffers
  gltf.bufferViews = gltf.bufferViews ?? [];
  for (const bv of gltf.bufferViews) {
    const srcBufIndex = bv.buffer ?? 0;
    const baseOffset = bufferOffsets[srcBufIndex]?.offset ?? 0;
    bv.buffer = 0;
    bv.byteOffset = (bv.byteOffset ?? 0) + baseOffset;
  }

  // 2) Embed external images into the single binary buffer
  for (const img of gltf.images ?? []) {
    if (img.uri && !img.uri.startsWith('data:')) {
      const imgBuf = await fetchBuffer(`${baseUrl}/${img.uri}`);
      const offset = totalBinLen;
      const aligned = pad4(imgBuf, 0x00);
      chunks.push(aligned);
      totalBinLen += aligned.length;

      const bvIndex = gltf.bufferViews.length;
      gltf.bufferViews.push({
        buffer: 0,
        byteOffset: offset,
        byteLength: imgBuf.length,
      });
      img.bufferView = bvIndex;
      if (!img.mimeType) {
        img.mimeType = img.uri.toLowerCase().endsWith('.png')
          ? 'image/png'
          : 'image/jpeg';
      }
      delete img.uri;
    }
  }

  const binChunkData = Buffer.concat(chunks);
  gltf.buffers = [{ byteLength: binChunkData.length }];

  const jsonRaw = Buffer.from(JSON.stringify(gltf), 'utf8');
  const jsonChunkData = pad4(jsonRaw, 0x20);

  const totalLength = 12 + 8 + jsonChunkData.length + 8 + binChunkData.length;
  const header = Buffer.alloc(12);
  header.write('glTF', 0, 'ascii');
  header.writeUInt32LE(2, 4);
  header.writeUInt32LE(totalLength, 8);

  const jsonHeader = Buffer.alloc(8);
  jsonHeader.writeUInt32LE(jsonChunkData.length, 0);
  jsonHeader.writeUInt32LE(0x4e4f534a, 4); // JSON

  const binHeader = Buffer.alloc(8);
  binHeader.writeUInt32LE(binChunkData.length, 0);
  binHeader.writeUInt32LE(0x004e4942, 4); // BIN

  const glb = Buffer.concat([
    header,
    jsonHeader,
    jsonChunkData,
    binHeader,
    binChunkData,
  ]);
  fs.writeFileSync(dest, glb);
  console.log(`[packed] ${relDest} (${(glb.length / 1024).toFixed(1)} KB)`);
}

async function main() {
  const directDownloads = [
    // 6 Grass variants (Quaternius CC0)
    [`${QUATERNIUS_BASE}/crops_pack/Grass_1.glb`, 'nature/grass_1.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Grass_2.glb`, 'nature/grass_2.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Grass_3.glb`, 'nature/grass_3.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Grass_4.glb`, 'nature/grass_4.glb'],
    [`${QUATERNIUS_BASE}/nature_pack/Grass.glb`, 'nature/grass_5.glb'],
    [`${QUATERNIUS_BASE}/nature_pack/Grass_2.glb`, 'nature/grass_6.glb'],

    // 6 Flower variants (Quaternius CC0)
    [`${QUATERNIUS_BASE}/crops_pack/Flower_1.glb`, 'nature/flower_1.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Flower_2.glb`, 'nature/flower_2.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Flower_3.glb`, 'nature/flower_3.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Flower_4.glb`, 'nature/flower_4.glb'],
    [`${QUATERNIUS_BASE}/nature_pack/Flowers.glb`, 'nature/flower_5.glb'],
    [`${QUATERNIUS_BASE}/nature_pack/CactusFlower_1.glb`, 'nature/flower_6.glb'],

    // 5 Mushroom variants (Quaternius CC0)
    [`${QUATERNIUS_BASE}/crops_pack/Mushroom_1.glb`, 'nature/mushroom_1.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Mushroom_2.glb`, 'nature/mushroom_2.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Mushroom_3.glb`, 'nature/mushroom_3.glb'],
    [`${QUATERNIUS_BASE}/crops_pack/Mushroom_4.glb`, 'nature/mushroom_4.glb'],
    [`${QUATERNIUS_BASE}/platformer_pack/Mushroom.glb`, 'nature/mushroom_5.glb'],

    // Quest board poster / sheet variants (Quaternius RPG Items CC0)
    [`${QUATERNIUS_BASE}/rpg_items_pack/Scroll.glb`, 'props/quest_poster_1.glb'],
    [`${QUATERNIUS_BASE}/rpg_items_pack/Book1_Open.glb`, 'props/quest_poster_2.glb'],

    // Chests with articulated lid (KayKit Dungeon Remastered CC0)
    [`${KAYKIT_DUNGEON_BASE}/chest.glb`, 'dungeon/chest_new.glb'],
    [`${KAYKIT_DUNGEON_BASE}/chest_gold.glb`, 'dungeon/chest_new_gold.glb'],

    // Gothic throne base chair (KayKit Dungeon Remastered CC0)
    [`${KAYKIT_DUNGEON_BASE}/chair.gltf.glb`, 'props/throne_chair.glb'],

    // Skeleton Crossbowman character (KayKit Skeletons 1.0 CC0, rigged + animated)
    [
      `${KAYKIT_SKEL_BASE}/Characters/gltf/Skeleton_Rogue.glb`,
      'characters/enemy_skeleton_crossbow.glb',
    ],

    // Mouse / Rat base (Quaternius Easy Enemies CC0, rigged + animated)
    [`${QUATERNIUS_BASE}/easy_enemies_pack/Rat.glb`, 'characters/mouse_1.glb'],
  ];

  await Promise.all(
    directDownloads.map(([url, dest]) => downloadGlb(url, dest)),
  );

  // Pack glTF + .bin + .png into self-contained .glb files (3 Cheeses + Skeleton Crossbow)
  await Promise.all([
    packRemoteGltfToGlb(
      KAYKIT_FOOD_BASE,
      'food_ingredient_cheese.gltf',
      'props/cheese_1.glb',
    ),
    packRemoteGltfToGlb(
      KAYKIT_FOOD_BASE,
      'food_ingredient_cheese_chopped.gltf',
      'props/cheese_2.glb',
    ),
    packRemoteGltfToGlb(
      KAYKIT_FOOD_BASE,
      'food_ingredient_cheese_slice.gltf',
      'props/cheese_3.glb',
    ),
    packRemoteGltfToGlb(
      `${KAYKIT_SKEL_BASE}/Assets/gltf`,
      'Skeleton_Crossbow.gltf',
      'items/skeleton_crossbow.glb',
    ),
  ]);

  // Create external drop-in folder for Sketchfab / Unity / Poly Pizza protected models
  const extDir = path.join(MODELS_DIR, 'external');
  ensureDir(extDir);
  fs.writeFileSync(
    path.join(extDir, 'README.txt'),
    [
      'Dossier de dépôt manuel des modèles .glb externes (Sketchfab, Unity Asset Store, Poly Pizza).',
      'Le jeu détecte automatiquement tout fichier .glb déposé ici (via external-manifest.json généré par Vite),',
      'le normalise automatiquement (Box3, pivot y=0, orientation +Z, sRGB/PBR, budget triangles/LOD) et l’anime sans crash.',
      '',
      'Noms de fichiers attendus :',
      '  - quest_board.glb          (Sketchfab: Wooden Medieval Market Notice Board)',
      '  - gothic_throne.glb        (Sketchfab: Gothic Throne)',
      '  - npc_start_mai.glb        (Sketchfab: Mai Shiranui — remplace Maire Moustache au départ)',
      '  - little_spirit.glb        (Poly Pizza: Petit Esprit — remplace Miaou-sprit)',
      '  - enemy_slime_new.glb      (Quaternius / Poly Pizza: Slime)',
      '  - enemy_ice_golem.glb      (Sketchfab: Ice Golem)',
      '  - enemy_goblin_new.glb     (Quaternius: Goblin)',
      '  - enemy_mimic.glb          (Unity Asset Store converti en .glb: Mimic)',
      '  - boss_rat_king_new.glb    (Sketchfab: Rat King)',
      '  - boss_dragon_new.glb      (Sketchfab: Dragon)',
      '  - mouse_2.glb              (Poly Pizza: Souris variante 2)',
      '  - mouse_3.glb              (Poly Pizza: Souris variante 3)',
      '',
    ].join('\n'),
    'utf8',
  );

  console.log('\nAll 28 new CC0 .glb assets fetched & packed successfully!');
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
