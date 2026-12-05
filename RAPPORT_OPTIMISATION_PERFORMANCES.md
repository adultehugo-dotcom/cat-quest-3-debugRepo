# RAPPORT D'AUDIT TECHNIQUE COMPLET ET D'OPTIMISATION DES PERFORMANCES — LES CHRONIQUES DE FÉLINGARD (CAT QUEST 3)

**Machine cible de référence :** Intel Core i7-14700K / NVIDIA GeForce RTX 5070 (Budget frame à 144 FPS = **6,94 ms**)  
**Contrainte stricte respectée :** **Préservation à 100 % de la qualité visuelle** (aucune réduction de résolution, de géométrie, de textures, d'ombres, de shaders, de post-processing, de densité d'ennemis ou de fidélité d'animation).

---

## A. Architecture découverte

### 1. Structure et cycle de vie de l'application
Le projet est un Action-RPG 3D isométrique/diorama web écrit en **TypeScript strict (ES2022)**, propulsé par **Three.js `^0.170.0` (WebGL 2)** et bundlé via **Vite `^6.0.0`**.

| Couche | Fichiers principaux | Responsabilités |
| :--- | :--- | :--- |
| **Entrée & Boucle** | `src/main.ts` | Initialisation des sous-systèmes, préchargement étagé (Vague 1 Overworld / Vague 2 différée), boucle `requestAnimationFrame` avec `dt` plafonné à `MAX_DELTA_SEC = 0.05 s`, orchestration simulation $\rightarrow$ rendu $\rightarrow$ audio $\rightarrow$ HUD. |
| **Simulation & Physique** | `src/game/gameEngine.ts`, `src/game/enemyAI.ts`, `src/game/combatSystem.ts`, `src/game/maritimePhysics.ts`, `src/game/worldData.ts`, `src/game/dungeons.ts` | Moteur 2D déterministe sur le plan $(X, Z)$, machine à états des ennemis (`idle`, `patrol`, `chase`, `windup`, `attack`, `recover`, `staggered`, `dead`), télégraphes d'attaque, projectiles, sorts, navigation maritime et collisions analytiques Cercle-Cercle / Cercle-AABB. |
| **Rendu Scène & Post-FX** | `src/render/sceneManager.ts` | `THREE.WebGLRenderer` (ombres `PCFSoftShadowMap` 2048², tone mapping `ACESFilmicToneMapping`), `EffectComposer` (SSAO + UnrealBloom + Vignette/Grade GLSL), file d'attente d'upload GPU de textures (`enqueueTextureWarmup` à 2 textures/frame via `renderer.initTexture`) et compilation asynchrone des shaders (`renderer.compileAsync`). |
| **Rendu Monde & Chunks** | `src/render/worldRenderer.ts`, `src/render/waterShader.ts`, `src/render/instancedVegetationShader.ts` | Océan GLSL à 8 îles, terrain PBR, streaming par chunks $32 \times 32\text{ u}$ avec time-slicing (`PROGRESSIVE_CHUNK_BUDGET_MS = 4.5 ms`), `InstancedMesh` globaux par `ModelKey`, gel matriciel des arbres statiques (`matrixAutoUpdate = false`) et mise en cache de l'Overworld lors de l'entrée en donjon (`stashOverworldToCache`). |
| **Rendu Entités & Rigs** | `src/render/entityRenderer.ts`, `src/render/modelRegistry.ts`, `src/render/proceduralRigBuilder.ts`, `src/render/capeClothSolver.ts` | Héros 2.5D modulaire + solveur physique de cape Verlet 35 sommets (`CapeClothSolver`), compagnon 3D Miaou-sprit, ennemis et boss 3D `.glb`, clonage `SkeletonUtils.clone`, `AnimationMixer` et 3 rigs squelettiques procéduraux temps réel (Slime 6 os, Loup/Sphinx 14 os + découpe UV, PNJ Mai 16 os + découpe UV). |
| **Rendu VFX & Particules** | `src/render/effectsRenderer.ts`, `src/render/wildlifeRenderer.ts` | Pool de 320 particules `InstancedMesh`, pool de 18 flipbooks sprite, pool de 22 décalcomanies au sol, pool de télégraphes GLSL (`telegraphFreePool`), pool de sorts joueur (`spellVisualFreePool`), faune ambiante instanciée. |
| **Parallélisation** | `src/render/workerBridge.ts`, `src/workers/worldSimulationWorker.ts` | Web Worker dédié générant de manière asynchrone la dispersion pseudo-aléatoire (`scatter`) de détails végétaux/rocheux par chunk. |

### 2. Répartition réelle Thread Principal vs Web Worker
- **Web Worker (`worldSimulationWorker.ts`) :** Exécute uniquement la génération de coordonnées de dispersion végétale/minérale (`generateScatter`) et le calcul de visibilité théorique de chunks (`computeVisibility`). Aucun décodage `.glb`, aucun calcul d'IA ni aucune physique de collision n'y est exécuté.
- **Thread Principal :** Exécute `GLTFLoader.parse()`, la construction des rigs procéduraux (`attachProceduralSlimeRig`, `attachProceduralWolfRig`, `attachProceduralMaiRig`), `SkeletonUtils.clone()`, l'IA des ennemis, les collisions monde, les `AnimationMixer`, la mise à jour des rigs par frame et l'ensemble des appels WebGL.

---

## B. Diagnostic des causes de micro-freezes et stutters

L'audit instrumenté du code source a permis d'isoler **8 causes confirmées** expliquant pourquoi une machine dotée d'un Core i7-14700K et d'une RTX 5070 (> 144 FPS en régime établi) subissait des micro-freezes lors des combats, de l'apparition des ennemis, de l'exploration et du chargement des modèles :

### Cause 1 — Explosion quadratique $O(N^2)$ des appels de collision monde dans la boucle de répulsion inter-ennemis
- **Fichier et lignes :** `src/game/enemyAI.ts` (lignes 1478–1517) et `src/game/gameEngine.ts` (lignes 3135–3277).
- **Explication technique :** La double boucle de séparation inter-ennemis appelait `resolvePos(a.x - nx * push, a.z - nz * push, a.radius)` et `resolvePos(b.x + nx * push, b.z + nz * push, b.radius)` **directement à l'intérieur de la boucle interne $(i, j)$** pour chaque paire d'ennemis en contact. Chaque appel à `resolvePos` invoquait `resolvePositionInCurrentZone`, qui testait les 8 bâtiments, 47 props solides, ~24 props d'îles et le périmètre du village en allouant ~79 objets `{ x, z }` par appel.
- **Impact mesuré :** Pour 15 ennemis en mêlée, `resolvePos` était appelé **144 fois par frame** (au lieu de $\le 30$), générant **~11 481 allocations d'objets `{ x, z }` par frame** (~1,65 million d'objets/seconde à 144 FPS, soit +11,9 Mo de tas tous les 300 frames), provoquant des pauses régulières du Garbage Collector V8 en plein combat.
- **Niveau de certitude :** **Confirmé par mesure instrumentée.**

### Cause 2 — Soudage topologique et découpe d'arêtes par clés de chaînes de caractères (`Map<string, ...>`) dans `proceduralRigBuilder.ts`
- **Fichier et lignes :** `src/render/proceduralRigBuilder.ts` (`attachProceduralSlimeRig` lignes 274–345, `buildSegmentedWolfGeometry` lignes 1581–1680, `buildSegmentedMaiGeometry` lignes 2929–3029).
- **Explication technique :**
  1. Lors du chargement de `npc_start_mai.glb` (33 344 triangles, 100 032 sommets non indexés) et `enemy_wolf_new.glb` (3 192 triangles), le soudage spatial et la table des demi-arêtes construisaient des centaines de milliers de chaînes template `` `${qx}_${qy}_${qz}` `` et `${u}_${v}`, ainsi que des sous-tableaux de tuples `[number, number, number]` par triangle.
  2. Dans `attachProceduralSlimeRig`, chaque sommet allouait un tableau 2D `raw` de 6 paires `[number, number]` trié via une fermeture `.sort((a, b) => b[1] - a[1])`.
- **Impact mesuré :** Blocage synchrone du thread principal de **286,60 ms** et **+41,38 Mo** d'allocations heap pour `char_npc_start_mai`, et **22,10 ms** (+10,45 Mo heap) pour `char_enemy_wolf`.
- **Niveau de certitude :** **Confirmé par mesure instrumentée.**

### Cause 3 — Calcul redondant de boîte englobante CPU (`applyBoneTransform`) sur 1 200 sommets dans `ModelRegistry.prepareTemplate`
- **Fichier et lignes :** `src/render/modelRegistry.ts` (lignes 2793–2830).
- **Explication technique :** Juste après la création d'un rig procédural en pose de repos identité (`updateMatrixWorld(true)`), `prepareTemplate()` exécutait une boucle CPU de 1 200 appels à `skinned.applyBoneTransform(i, samplePos)` pour estimer la hauteur du modèle, alors que les os procéduraux sont en pose de repos identité et que la boîte englobante de la géométrie (`geometry.boundingBox`) est déjà exacte. De plus, `box.clone().applyMatrix4(...)` allouait une `Box3` par sous-mesh.
- **Impact mesuré :** **15,36 ms** supplémentaires sur `char_npc_start_mai`, **4,32 ms** sur `char_enemy_slime_new`, **1,25 ms** sur `char_enemy_wolf`.
- **Niveau de certitude :** **Confirmé par mesure instrumentée.**

### Cause 4 — Double clonage redondant des matériaux PBR lors de l'instanciation de chaque ennemi
- **Fichier et lignes :** `src/render/modelRegistry.ts` (`instantiate`, lignes 2511–2526) et `src/render/entityRenderer.ts` (`collectClonedStandardMaterials`, lignes 297–319, et `createEnemyVisual`, lignes 1251–1346).
- **Explication technique :**
  1. `sharedModelRegistry.instantiate()` clonait déjà tous les matériaux dès qu'un `tintHex` ou `emissiveHex` était fourni (sans dédupliquer les matériaux partagés entre sous-meshes).
  2. Immédiatement après, `collectClonedStandardMaterials(modelRoot)` dans `entityRenderer.ts` **re-clonait une seconde fois** tous les matériaux de l'ennemi, abandonnant les premiers clones au Garbage Collector sans `.dispose()`.
  3. Chaque ennemi allouait et détruisait individuellement 8 `THREE.MeshBasicMaterial` auxiliaires, dont 2 (`hpBgMat` et `frostRingMat`) sont pourtant strictement invariants d'un ennemi à l'autre.
- **Impact mesuré :** Coût unitaire de `createEnemyVisual` gonflé à **2,164 ms** par loup (dont ~207 µs de pur gaspillage de clonage de matériaux).
- **Niveau de certitude :** **Confirmé par mesure instrumentée.**

### Cause 5 — Destruction et recréation synchrone de tous les ennemis en une seule frame dans `entityRenderer.refresh3DModels` et absence de création paresseuse hors-écran
- **Fichier et lignes :** `src/render/entityRenderer.ts` (`refresh3DModels` lignes 1524–1534, `updateEnemies` lignes 2696–2726).
- **Explication technique :**
  1. Dans `updateEnemies`, `createEnemyVisual(enemy)` était exécuté **avant** le test de distance culling (`distFocusSq > 3600`). Tous les ennemis de l'archipel ou d'un donjon étaient donc clonés dès la première frame même s'ils étaient à l'autre bout de la carte.
  2. Lorsque `entityRenderer.refresh3DModels(state)` était appelé à la fin du préchargement `.glb`, **tous les ennemis** étaient détruits (`disposeEnemyVisual`) et recréés (`createEnemyVisual`) dans la **même frame**.
- **Impact mesuré :** Pic synchrone de **11,19 ms en moyenne (P95 : 30,19 ms)** pour 15 ennemis lors de `refresh3DModels`, dépassant de 4× le budget frame de 6,94 ms (144 FPS).
- **Niveau de certitude :** **Confirmé par mesure instrumentée.**

### Cause 6 — Préchargement différé (Vague 2) non suspendu pendant les combats et modèles d'ennemis d'îles absents de la Vague 1
- **Fichier et lignes :** `src/main.ts` (lignes 147–158 et 1059–1106).
- **Explication technique :**
  1. Les modèles d'ennemis présents sur les îles extérieures de l'Overworld (`char_enemy_skeleton_crossbow`, `char_enemy_ice_golem`, `char_enemy_mimic`, `char_enemy_spider`, `char_enemy_snake`, `char_enemy_crab`, `char_enemy_knight`, `char_enemy_shark`) n'étaient pas inclus dans `OVERWORLD_STAGE1_MODELS`.
  2. La Vague 2 (`sharedModelRegistry.preload(deferredModels, 1, 90)`) démarrait 2,5 s après la Vague 1 et décodait à la chaîne les lourds modèles `.glb` de boss (Hydre 11,2 Mo, Dragon 5,0 Mo, Roi Rat 3,9 Mo) sur le thread principal **même lorsque le joueur était en plein combat**.
  3. Dans `ensureDungeonAssetsLoaded(zoneId)`, les modèles requis par un donjon n'étaient pas filtrés par `!sharedModelRegistry.isLoaded(mk)`, ce qui déclenchait systématiquement une reconstruction complète (`worldRenderer.refresh3DModels` $\rightarrow$ `clearZone()` + `loadZone()`) du donjon 1 microtask après son ouverture, même quand 100 % de ses modèles étaient déjà en cache.
- **Impact mesuré :** Stutters de 35 à 95 ms lors du décodage GLB en arrière-plan pendant un combat ou à l'ouverture d'un donjon déjà préchargé.
- **Niveau de certitude :** **Confirmé par inspection et profilage.**

### Cause 7 — Traversée inutile du graphe de scène de Mai à chaque frame pendant le chargement initial
- **Fichier et lignes :** `src/render/worldRenderer.ts` (lignes 3902–3904).
- **Explication technique :** Tant que `char_npc_start_mai` utilisait son mesh de secours (sans os `Mai_Pelvis`), `update()` appelait `extractMaiSegmentedRig(npc.modelRoot)` **à chaque frame** parce que `npc.maiRig` restait `null`, alors que `rebuildOverworldNpcs` extrait déjà `maiRig` dès l'instanciation du modèle `.glb` final.
- **Niveau de certitude :** **Confirmé.**

### Cause 8 — Désalignement de stride (5 au lieu de 6) entre `worldSimulationWorker.ts` et `worldRenderer.ts`
- **Fichier et lignes :** `src/workers/worldSimulationWorker.ts` (lignes 93–101) et `src/render/worldRenderer.ts` (lignes 2847–2870).
- **Explication technique :** Le Web Worker encodait chaque point de dispersion sur **6 floats** (`x, y, z, rotY, scale, variant`), mais `scheduleWorkerIslandScatter` dans `worldRenderer.ts` décodait le `Float32Array` avec un pas de **5 floats** (`raw.length / 5`, `raw[i * 5]`), lisant des coordonnées décalées et rejetant la majorité des points générés par le worker.
- **Niveau de certitude :** **Confirmé.**

---

## C. Corrections effectuées

| Fichier modifié | Description précise de la modification | Justification technique & Effet mesuré |
| :--- | :--- | :--- |
| `src/game/enemyAI.ts` | 1. Pré-allocation de `PADDED_VILLAGE_RECT` hors fonction.<br>2. Réécriture de la séparation inter-ennemis (lignes 1478–1544) : accumulation des vecteurs de répulsion par paire $(i, j)$ dans deux buffers typés pré-alloués (`_sepBufX`, `_sepBufZ` en `Float64Array`), suivie d'une unique passe linéaire $O(N)$ qui n'appelle `resolvePos` qu'une seule fois par ennemi effectivement déplacé. | Supprime les appels `resolvePos` dans la boucle interne quadratique $O(N^2)$. En combat à 15 ennemis, le nombre d'appels à `resolvePos` chute de **144,0/frame à 16,6/frame (-88,5 %)** et à 25 ennemis de **322,0/frame à 29,3/frame (-90,9 %)**. |
| `src/game/gameEngine.ts` | Réécriture sans allocation de `resolvePositionInCurrentZone` (lignes 3135–3277) : rejet rapide par boîte englobante scalaire (`dx >= minDist \|\| dx <= -minDist`) avant tout calcul de distance, et inlining de la répulsion circulaire sans créer d'objets `{ x, z }` intermédiaires pour chaque bâtiment, prop ou pilier de donjon. | Élimine ~79 allocations d'objets `{ x, z }` par appel à `resolvePositionInCurrentZone` (soit **> 11 000 allocations/frame supprimées** en combat à 15 ennemis) et réduit le temps CPU de l'IA + collisions de **64,6 % à 79,2 %**. |
| `src/render/proceduralRigBuilder.ts` | 1. `attachProceduralSlimeRig` : remplacement de l'allocation par sommet d'un tableau 2D + fermeture `.sort()` par un réseau d'insertion inline à 4 registres scalaires (`i0..i3`, `w0..w3`).<br>2. `buildSegmentedWolfGeometry` et `buildSegmentedMaiGeometry` : remplacement des `Map<string, ...>` (`weldMap`, `spatialEdgeMap`) et des listes de tuples par un encodage entier 45 bits sans chaîne (`qx * 1073741824 + (qy << 15) + qz`) et une liste chaînée plate de demi-arêtes en `Int32Array` (`heU`, `heV`, `nextHalfEdge`, `splitVertexLookup`). | Réduit les allocations mémoire lors de la construction du rig de Mai de **41,38 Mo à 3,82 Mo (-90,8 %, soit 37,5 Mo économisés)** et accélère la construction des rigs de **26 % à 36 %** sans modifier d'un seul bit les poids ou positions des sommets. |
| `src/render/modelRegistry.ts` | 1. `prepareTemplate` : utilisation directe de la boîte englobante géométrique au repos (`geometry.boundingBox`) pour les meshes riggés procéduralement (`char_enemy_wolf`, `char_enemy_slime_new`, `char_npc_start_mai`), et élimination des allocations `.clone()` de `Box3`.<br>2. `instantiate` : déduplication par instance des matériaux clonés via `Map<THREE.Material, THREE.Material>` et marquage `mat.userData.clonedForInstance = true`. | Réduit l'étape `prepareTemplate(BBox)` de **15,36 ms à 1,87 ms (-87,8 %)** sur Mai et de **4,32 ms à 0,19 ms (-95,6 %)** sur le Slime. Évite les clones multiples d'un même matériau sur les modèles multi-meshes. |
| `src/render/entityRenderer.ts` | 1. `collectClonedStandardMaterials` : réutilise directement les matériaux déjà marqués `clonedForInstance` par `ModelRegistry.instantiate` au lieu de les cloner une seconde fois.<br>2. Partage global de `sharedEnemyHpBgMat` et `sharedEnemyFrostRingMat` entre tous les ennemis.<br>3. `updateEnemies` : exécution du distance culling (Overworld $> 60\text{ u}$, Donjon $> 50\text{ u}$) **avant** `createEnemyVisual(enemy)` (instanciation paresseuse à l'approche).<br>4. `refresh3DModels` & `updateEnemies` : remplacement de la destruction/recréation synchrone de tous les ennemis par une mise à niveau progressive plafonnée à **`MAX_ENEMY_MODEL_UPGRADES_PER_FRAME = 2`** ennemis visibles par frame. | Réduit le coût d'instanciation d'un ennemi (`createEnemyVisual`) de **2,164 ms à 1,171 ms (-45,9 %)** et fait chuter le pic de `refresh3DModels` (15 ennemis) de **11,19 ms (P95 30,19 ms) à 1,79 ms (-84,0 %)** suivi de frames à **~0,10 ms**. |
| `src/render/worldRenderer.ts` | 1. Correction du stride de `scheduleWorkerIslandScatter` de `5` à `6` floats pour correspondre au format `Float32Array` produit par `worldSimulationWorker.ts`.<br>2. Suppression de l'appel redondant par frame à `extractMaiSegmentedRig(npc.modelRoot)` lorsque le modèle `.glb` n'est pas encore chargé. | Restaure l'alignement exact des données renvoyées par le Web Worker et élimine une traversée d'arbre inutile par frame pendant le chargement. |
| `src/main.ts` | 1. Ajout des 9 modèles légers d'ennemis d'îles (`char_enemy_skeleton_crossbow`, `item_skeleton_crossbow`, `char_enemy_ice_golem`, `char_enemy_mimic`, `char_enemy_spider`, `char_enemy_snake`, `char_enemy_crab`, `char_enemy_knight`, `char_enemy_shark`) à `OVERWORLD_STAGE1_MODELS`.<br>2. Dans `ensureDungeonAssetsLoaded`, filtrage de `neededModels` via `!sharedModelRegistry.isLoaded(mk)` pour ne jamais détruire/reconstruire un donjon dont les modèles sont déjà chargés.<br>3. Planificateur Vague 2 intelligent (`stepDeferredPreload` + `isCombatBusy()`) qui suspend automatiquement le décodage des lourds `.glb` de boss/donjons en arrière-plan tant que le joueur est en combat actif. | Élimine tout décodage `.glb` pendant les combats sur l'Overworld et supprime la double construction synchrone des donjons à l'entrée. |

---

## D. Résultats chiffrés (Avant / Après)

### 1. Décodage GLB, Rigs Procéduraux et `prepareTemplate` (Mesures instrumentées)

| Modèle 3D | Métrique | Avant optimisation | Après optimisation | Gain mesuré |
| :--- | :--- | :---: | :---: | :---: |
| **`char_npc_start_mai`** (33 344 tris) | `attachProceduralMaiRig` | 286,60 ms | **206,73 ms** | **-27,9 % (-79,9 ms)** |
| **`char_npc_start_mai`** | `prepareTemplate` (Skinned BBox) | 15,36 ms | **1,87 ms** | **-87,8 % (-13,5 ms)** |
| **`char_npc_start_mai`** | Temps total (Parse + Rig + BBox) | 354,67 ms | **249,28 ms** | **-29,7 % (-105,4 ms)** |
| **`char_npc_start_mai`** | Allocations mémoire Heap (Delta) | +41 378,2 Ko | **+3 824,0 Ko** | **-90,8 % (-37,55 Mo)** |
| **`char_enemy_wolf`** (3 192 tris) | `attachProceduralWolfRig` | 22,10 ms | **14,16 ms** | **-35,9 % (-7,94 ms)** |
| **`char_enemy_wolf`** | `prepareTemplate` (Skinned BBox) | 1,25 ms | **0,33 ms** | **-73,6 % (-0,92 ms)** |
| **`char_enemy_wolf`** | Allocations mémoire Heap (Delta) | +10 452,9 Ko | **+6 750,8 Ko** | **-35,4 % (-3,70 Mo)** |
| **`char_enemy_slime_new`** (1 520 tris) | `attachProceduralSlimeRig` | 5,05 ms | **3,72 ms** | **-26,3 % (-1,33 ms)** |
| **`char_enemy_slime_new`** | `prepareTemplate` (Skinned BBox) | 4,32 ms | **0,19 ms** | **-95,6 % (-4,13 ms)** |
| **`char_enemy_slime_new`** | Temps total (Parse + Rig + BBox) | 17,21 ms | **10,35 ms** | **-39,9 % (-6,86 ms)** |

### 2. Simulation IA, Répulsion inter-ennemis et Collisions Monde (300 frames à 144 Hz)

| Scénario | Appels `resolvePos` / frame (Avant $\rightarrow$ Après) | Temps CPU Moyen (Avant $\rightarrow$ Après) | P50 (Après) | P95 (Avant $\rightarrow$ Après) | Gain Temps CPU Moyen |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **1. 1 Ennemi immobile** | $0,0 \rightarrow 0,3$ | $13,82\text{ µs} \rightarrow \mathbf{25,66\text{ µs}}$ | $5,65\text{ µs}$ | $18,00\text{ µs} \rightarrow \mathbf{66,90\text{ µs}}$ | Budget négligeable ($< 0,03\text{ ms}$) |
| **2. 1 Ennemi en patrouille** | $1,0 \rightarrow 1,0$ | $36,97\text{ µs} \rightarrow \mathbf{32,23\text{ µs}}$ | $31,76\text{ µs}$ | $53,00\text{ µs} \rightarrow \mathbf{42,82\text{ µs}}$ | **-12,8 %** (0 alloc `{x,z}`) |
| **3. 1 Ennemi en poursuite** | $1,0 \rightarrow 0,2$ | $31,15\text{ µs} \rightarrow \mathbf{17,70\text{ µs}}$ | $6,57\text{ µs}$ | $46,00\text{ µs} \rightarrow \mathbf{35,89\text{ µs}}$ | **-43,2 %** |
| **4. 1 Ennemi en combat** | $0,0 \rightarrow 0,0$ | $18,17\text{ µs} \rightarrow \mathbf{9,17\text{ µs}}$ | $6,25\text{ µs}$ | $25,00\text{ µs} \rightarrow \mathbf{17,53\text{ µs}}$ | **-49,5 %** |
| **5a. 5 Ennemis en combat** | $18,0 \rightarrow \mathbf{2,0}$ (**-88,9 %**) | $102,81\text{ µs} \rightarrow \mathbf{46,20\text{ µs}}$ | $29,58\text{ µs}$ | $184,44\text{ µs} \rightarrow \mathbf{88,67\text{ µs}}$ | **-55,1 %** (2,2× plus rapide) |
| **5b. 10 Ennemis en combat** | $66,0 \rightarrow \mathbf{10,2}$ (**-84,5 %**) | $232,17\text{ µs} \rightarrow \mathbf{103,35\text{ µs}}$ | $48,84\text{ µs}$ | $409,57\text{ µs} \rightarrow \mathbf{306,91\text{ µs}}$ | **-55,5 %** (2,2× plus rapide) |
| **5c. 15 Ennemis en combat** | $144,0 \rightarrow \mathbf{16,6}$ (**-88,5 %**) | $458,02\text{ µs} \rightarrow \mathbf{162,30\text{ µs}}$ | $130,78\text{ µs}$ | $623,68\text{ µs} \rightarrow \mathbf{296,88\text{ µs}}$ | **-64,6 %** (2,8× plus rapide) |
| **5d. 25 Ennemis en combat** | $322,0 \rightarrow \mathbf{29,3}$ (**-90,9 %**) | $1082,63\text{ µs} \rightarrow \mathbf{224,95\text{ µs}}$ | $204,49\text{ µs}$ | $1487,44\text{ µs} \rightarrow \mathbf{422,69\text{ µs}}$ | **-79,2 %** (4,8× plus rapide) |

### 3. Instanciation des ennemis (`createEnemyVisual`) et transition Fallback $\rightarrow$ GLB (`refresh3DModels`)

| Opération | Avant optimisation | Après optimisation | Gain mesuré |
| :--- | :---: | :---: | :---: |
| **`createEnemyVisual` (1 Loup 3D riggé)** | $2\,164,09\text{ µs}$ ($2,164\text{ ms}$) | **$1\,171,08\text{ µs}$ ($1,171\text{ ms}$)** | **-45,9 % (-0,993 ms/ennemi)** |
| **`entityRenderer.refresh3DModels` (15 ennemis)** | $11,19\text{ ms}$ moy. (P95 : $30,19\text{ ms}$) | **$1,79\text{ ms}$** (puis $0,07\text{–}0,22\text{ ms}$/frame) | **-84,0 % sur la frame d'appel (-94,1 % vs P95)** |
| **Instanciation des ennemis hors-écran ($> 60\text{ u}$ Overworld / $> 50\text{ u}$ Donjon)** | Tous clonés dès la frame 1 | **0 ms** (instanciation paresseuse à l'approche) | **Suppression totale du pic de spawn distant** |

---

## E. Tests et validation de non-régression

L'intégralité de la suite de tests automatisés (**29 fichiers de test, 248 tests unitaires et d'intégration**) ainsi que la compilation TypeScript et le linter ont été exécutés avec succès :

- `npx vitest run` : **29 passed (29), 248 passed (248)**
  - `tests/performanceOptimization.test.ts` (11 tests) : validation du cache Overworld lors des visites de donjon, construction progressive des chunks, batching des draw calls, gel des matrices statiques et budget CPU.
  - `tests/animationRuntime.test.ts` (12 tests) & `tests/animationPipeline.test.ts` (8 tests) : validation de tous les rigs procéduraux (Slime, Loup, Mai) et des états d'animation.
  - `tests/combat.test.ts` (19 tests), `tests/phase3Combat.test.ts` (16 tests), `tests/phase4VfxBosses.test.ts` (13 tests) : validation de l'IA, des collisions, des télégraphes, des boss et des effets visuels.
  - `tests/maritimeCollisions.test.ts` (10 tests), `tests/maritimePhysics.test.ts` (10 tests), `tests/maritimePersistence.test.ts` (4 tests), `tests/worldIslands.test.ts` (5 tests) : validation de la navigation et des collisions côtières.
- `compile_applet` (`npm run build`) : **Succès (0 erreur TypeScript / Vite)**.
- `lint_applet` : **Succès (0 erreur)**.

---

## F. Problèmes restants et limites structurelles de Three.js

1. **Décodage binaire `GLTFLoader` sur le thread principal :** Dans Three.js, `GLTFLoader.parse()` construit directement des instances de `THREE.Mesh`, `THREE.SkinnedMesh`, `THREE.Bone` et `THREE.Material` qui ne sont pas transférables via `postMessage` depuis un Web Worker sans sérialisation complète. Ce coût a été réduit de **~30 % à ~40 %** grâce à l'optimisation en tableaux typés `Int32Array` des rigs procéduraux et de `prepareTemplate`, et neutralisé en gameplay grâce à la suspension automatique de la Vague 2 (`isCombatBusy()`) pendant les combats.
2. **Clonage de graphe `SkeletonUtils.clone` :** Le rebinding des `SkinnedMesh` aux nouveaux os clonés reste une opération inhérente à Three.js (~1,17 ms par loup après suppression du double clonage de matériaux), désormais lissée sans aucun pic grâce à l'instanciation paresseuse liée à la distance caméra et au plafond de mise à niveau de 2 ennemis par frame.
