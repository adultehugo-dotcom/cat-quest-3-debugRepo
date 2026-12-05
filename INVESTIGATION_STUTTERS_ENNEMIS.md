# INVESTIGATION CIBLÉE — STUTTERS LORS DES COMBATS, DE L'EXPLORATION ET DU CHARGEMENT DES ENNEMIS

**Projet :** *Les Chroniques de Félingard*  
**Nature du document :** Rapport d'investigation technique factuel et mesures instrumentées (aucune modification du code source, aucune optimisation appliquée, aucune recommandation formulée).  
**Cible de référence :** Budget frame à 144 FPS = **6,94 ms** par frame (budget à 60 FPS = **16,67 ms** par frame).

---

## TABLE DES MATIÈRES

1. [Fonctionnement complet du spawn des ennemis](#1-fonctionnement-complet-du-spawn-des-ennemis)
2. [Calendrier de chargement des modèles 3D et parsing GLB en cours de jeu](#2-calendrier-de-chargement-des-modèles-3d-et-parsing-glb-en-cours-de-jeu)
3. [Préchargement et remplacement à chaud des modèles de secours (`refresh3DModels`)](#3-préchargement-et-remplacement-à-chaud-des-modèles-de-secours-refresh3dmodels)
4. [Coût d'instanciation visuelle, `AnimationMixer` et double clonage de matériaux](#4-coût-dinstanciation-visuelle-animationmixer-et-double-clonage-de-matériaux)
5. [Coût des rigs procéduraux (`proceduralRigBuilder.ts`)](#5-coût-des-rigs-procéduraux-proceduralrigbuilderts)
6. [Calculs par ennemi et par frame (IA, collisions et répulsion $O(N^2)$)](#6-calculs-par-ennemi-et-par-frame-ia-collisions-et-répulsion-on2)
7. [Allocations mémoire répétées et créations/destructions d'objets Three.js](#7-allocations-mémoire-répétées-et-créationsdestructions-dobjets-threejs)
8. [Systèmes actifs pour les ennemis hors écran (IA, rigs et `frustumCulled = false`)](#8-systèmes-actifs-pour-les-ennemis-hors-écran-ia-rigs-et-frustumculled--false)
9. [Répartition réelle entre Web Workers et Thread Principal](#9-répartition-réelle-entre-web-workers-et-thread-principal)
10. [Superposition d'opérations lourdes simultanées (Spawn, Exploration, Combat)](#10-superposition-dopérations-lourdes-simultanées-spawn-exploration-combat)
11. [Mesures instrumentées par scénario (Temps CPU et Allocations)](#11-mesures-instrumentées-par-scénario-temps-cpu-et-allocations)
12. [Distinction stricte : Problèmes confirmés vs Hypothèses](#12-distinction-stricte--problèmes-confirmés-vs-hypothèses)

---

## 1. Fonctionnement complet du spawn des ennemis

Le cycle d'apparition des ennemis est divisé en deux étapes découplées : l'**instanciation logique** dans `GameEngine` (`this.state.enemies`) et l'**instanciation visuelle 3D** à la volée dans `EntityRenderer.updateEnemies`.

### 1.1. Instanciation logique (`src/game/gameEngine.ts` et `src/game/enemyAI.ts`)

1. **Initialisation et chargement de zone (`GameEngine.loadZone`, `src/game/gameEngine.ts:1626-1745`) :**
   - Appelée dès le constructeur `new GameEngine()` (`ligne 414`), lors de `startNewGame()` (`ligne 492`) ou lors d'une transition entre l'overworld et un donjon (`checkInteractionOrTransition`, `lignes 2070-2201`).
   - **En Overworld (`zoneId === 'overworld'`, `lignes 1680-1693`) :** appelle `this.populateOverworldIslandEntities(this.state.islandId)` (`lignes 3276-3298`), qui ne peuple que les ennemis de l'île active :
     - Sur l'île principale `'felingard'` : parcourt `OVERWORLD_DATA.camps` (`src/data/overworld.ts`) contenant 7 camps pour un total de **15 ennemis** (`lignes 3279-3285`).
     - Sur les 6 îles secondaires (`NEW_ISLANDS[islandId]`) : parcourt `island.camps` contenant **3 à 4 ennemis** par île (`lignes 3291-3296`).
     - Si la totalité des 7 îles était agrégée, le total défini dans les données est de 38 ennemis, mais seule l'île courante (`islandId`) est présente dans `this.state.enemies`.
   - **Changement d'île en Overworld (`GameEngine.switchActiveIsland`, `src/game/gameEngine.ts:3304-3323`) :**
     - Lors de l'accostage sur une nouvelle île (`beginDisembarking`, `lignes 3401-3427`), `switchActiveIsland(targetIslandId)` remplace intégralement `this.state.enemies` par les ennemis de la nouvelle île via `populateOverworldIslandEntities(targetIslandId)`.
   - **En Donjon (`zoneId !== 'overworld'`, `src/game/gameEngine.ts:1693-1721`) :**
     - Parcourt `def.spawns` (`DUNGEONS[zoneId]`, entre **8 et 11 ennemis + 1 boss**) et appelle `createEnemyInstance(sp)` (`src/game/enemyAI.ts:96-143`) pour chaque point de spawn non encore vaincu.
2. **Respawn automatique en Overworld (`updateEnemies`, `src/game/enemyAI.ts:1165-1193`) :**
   - Lorsqu'un ennemi non-boss meurt en overworld (`state === 'dead'`), son `respawnTimer` est initialisé à `OVERWORLD_RESPAWN_TIME = 45` secondes (`src/game/enemyAI.ts:27`, assigné dans `src/game/gameEngine.ts:2747`).
   - À l'expiration des 45 secondes (`lignes 1176-1191`), l'ennemi est réinitialisé sur place (`state = 'idle'`, `hp = maxHp`, `x = homeX`, `z = homeZ`, `activeStatuses = []`).

### 1.2. Instanciation visuelle synchrone pendant la boucle de rendu (`src/render/entityRenderer.ts`)

- `EntityRenderer` ne pré-instancie aucun ennemi lors de `loadZone`.
- À chaque frame, `EntityRenderer.update(state, dt)` (`src/render/entityRenderer.ts:1536-1565`) appelle `this.updateEnemies(state, dt)` (`lignes 2675-3354`).
- Pour chaque `enemy` de `state.enemies` dont `state !== 'dead'` :
  - Ligne 2699 : `let vis = this.enemies.get(enemy.id);`
  - Lignes 2700–2703 : si `vis` n'existe pas dans la `Map`, **`this.createEnemyVisual(enemy)` (`lignes 1064-1402`) est exécuté de manière synchrone au milieu de la frame de rendu**, et l'objet `vis.root` est ajouté à `this.enemyGroup` (`ligne 2702`).
  - Lignes 3348–3353 : à la fin de `updateEnemies`, toute entrée `vis` présente dans `this.enemies` dont l'`id` n'est plus dans `activeIds` (ennemi mort dont l'animation de mort est terminée, ou changement d'île/zone) subit immédiatement `this.disposeEnemyVisual(vis)` (`lignes 1404-1440`).

---

## 2. Calendrier de chargement des modèles 3D et parsing GLB en cours de jeu

### 2.1. Ordre exact d'initialisation (`src/main.ts`)

Dans `bootstrap()` (`src/main.ts:1005-1240`) :
1. **Lignes 1005–1024 :** Création synchrone de `GameEngine`, `SceneManager`, `WorldRenderer`, `EntityRenderer`, `EffectsRenderer`.
2. **Lignes 1026–1029 :** Enregistrement d'un listener global `sharedModelRegistry.onModelLoaded((_key, templateRoot) => { sceneManager.enqueueTextureWarmup(templateRoot); })`.
3. **Lignes 1082–1106 :** Lancement asynchrone (non bloquant) du préchargement en deux vagues :
   - **Vague 1 (`OVERWORLD_STAGE1_MODELS`, 67 clés de modèles, définies aux `lignes 91-158`) :**
     ```ts
     void sharedModelRegistry.preload(OVERWORLD_STAGE1_MODELS, 4, 10)
     ```
     Télécharge et parse les 67 modèles par lots de `concurrency = 4` avec une pause `setTimeout` de `batchPauseMs = 10` ms entre chaque lot (`src/render/modelRegistry.ts:2568-2593`).
   - **Vague 2 (Modèles différés : donjons, boss et ennemis lourds, `lignes 1095-1105`) :**
     Exactement **2 500 ms après la fin de la Vague 1** (`window.setTimeout(..., 2500)` à la `ligne 1096`), le jeu lance :
     ```ts
     void sharedModelRegistry.preload(deferredModels, 1, 90);
     ```
     Cette Vague 2 charge les **18 modèles restants** de `ALL_PRELOAD_MODELS` (`lignes 161-180`) à raison de 1 modèle toutes les 90 ms **pendant que le joueur explore et combat déjà en overworld**.
4. **Lignes 1230–1232 :** `worldRenderer.loadZone(engine.state.zoneId, engine.state)` et `entityRenderer.update(engine.state, 0)` sont appelés **immédiatement au démarrage**, avant qu'aucun fichier `.glb` de la Vague 1 n'ait terminé son chargement réseau.

### 2.2. Le parsing GLB et la préparation géométrique se produisent-ils pendant le gameplay ?

**Oui, c'est confirmé par le code (`src/main.ts:1082-1106`, `src/main.ts:1048-1078` et `src/render/modelRegistry.ts:2610-2873`) :**

1. **Pendant les premières secondes de jeu (Vague 1) :** Si la partie démarre immédiatement (`?autostart=1` à la `ligne 1235` ou clic rapide sur « Nouvelle Partie »), la Vague 1 (`OVERWORLD_STAGE1_MODELS`) est encore en train de parser ses 67 fichiers `.glb`, incluant :
   - `char_npc_start_mai` (`public/assets/models/external/npc_start_mai.glb`, 3,03 Mo, 33 344 triangles)
   - `char_enemy_goblin_new` (`public/assets/models/external/enemy_goblin_new.glb`, 7,67 Mo, 7 528 triangles, 165 os)
   - `char_enemy_wolf` (`public/assets/models/external/enemy_wolf_new.glb`, 728,8 Ko, 3 192 triangles)
   - `char_enemy_slime_new` (`public/assets/models/external/enemy_slime_new.glb`, 85,8 Ko, 1 520 triangles)
2. **Pendant l'exploration et les premiers combats en Overworld (Vague 2, `t = fin_vague_1 + 2,5 s`) :**
   La Vague 2 (`deferredModels`, `src/main.ts:161-180`) déclenche le téléchargement, le parsing `GLTFLoader` sur le thread principal et `prepareTemplate()` pour les modèles les plus lourds du projet alors que le joueur est en plein déplacement ou combat :
   - `char_boss_rat_king_new` (`public/assets/models/external/boss_rat_king_new.glb` : **12,42 Mo**, **37 415 sommets**, **64 611 triangles**).
   - `char_boss_dragon_new` (`public/assets/models/external/boss_dragon_new.glb` : **7,40 Mo**, **12 390 sommets**, **19 436 triangles**, **252 os**).
   - `char_enemy_skeleton_crossbow` (`public/assets/models/characters/enemy_skeleton_crossbow.glb` : **4,71 Mo**, **5 259 sommets**, **328 os**).
   - `char_enemy_ice_golem` (`public/assets/models/external/enemy_ice_golem.glb` : **4,38 Mo**, **4 633 sommets**, **63 os**).
   - `char_enemy_mimic` (`public/assets/models/external/enemy_mimic.glb` : **4,33 Mo**, **3 375 sommets**, **40 os**).
3. **À l'entrée d'un donjon (`ensureDungeonAssetsLoaded`, `src/main.ts:1048-1078`) :**
   Lorsque l'événement `zone_transition` survient (`src/main.ts:1162`), `worldRenderer.loadZone` est appelé immédiatement (`ligne 1161`), puis `ensureDungeonAssetsLoaded(engine.state.zoneId)` lance `sharedModelRegistry.preload(neededModels, 3, 8)` (`ligne 1064`) en parallèle pendant que le joueur se déplace déjà dans le donjon.
4. **Traitement synchrone lourd dans le callback de fin de chargement de chaque `.glb` (`ModelRegistry.loadTemplate` -> `prepareTemplate`, `src/render/modelRegistry.ts:2628, 2713-2873`) :**
   Dès qu'un fichier `.glb` finit d'être parsé par `GLTFLoader`, `prepareTemplate` s'exécute **synchronement sur le thread principal** :
   - **Lignes 2730–2735 :** Construction synchrone des rigs procéduraux (`attachProceduralWolfRig`, `attachProceduralSlimeRig`, `attachProceduralMaiRig`).
   - **Lignes 2765–2783 (`clampOversizedEmbeddedTexture`) :** Pour chaque texture embarquée dont une dimension dépasse `MAX_EMBEDDED_TEXTURE_SIZE = 2048` px, crée un `<canvas>` HTML 2D et exécute `ctx.drawImage(img, 0, 0, targetW, targetH)` **synchronement sur le thread principal** pour redimensionner l'image CPU avant upload WebGL.
   - **Lignes 2796–2816 :** Pour chaque `SkinnedMesh` du modèle chargé, exécute une boucle CPU allant jusqu'à **1 200 sommets par `SkinnedMesh`** appelant `skinned.applyBoneTransform(i, tmpVert)` et `tmpVert.applyMatrix4(skinned.matrixWorld)` afin de calculer la boîte englobante (`Box3`).
   - **Ligne 2634 (`notifyModelLoaded`) :** Envoie toutes les textures du modèle dans `sceneManager.enqueueTextureWarmup(templateRoot)` (`src/render/sceneManager.ts:1633-1673`), qui appelle `this.renderer.initTexture(tex)` (jusqu'à 4 textures par frame dans `sceneManager.render()` à la `ligne 1694`), forçant le décodage et l'upload synchrone `gl.texImage2D` vers le GPU pendant le rendu.

---

## 3. Préchargement et remplacement à chaud des modèles de secours (`refresh3DModels`)

### 3.1. Utilisation initiale des modèles procéduraux de secours (`buildFallbackModel`)

- Lorsqu'un ennemi, PNJ ou décor est instancié via `sharedModelRegistry.instantiate(key, options)` (`src/render/modelRegistry.ts:2471-2562`) avant que son `.glb` ne soit présent dans `this.templates`, `this.getOrCreateFallbackTemplate(key)` (`lignes 2701-2711`) génère un modèle procédural en géométries primitives (`buildStylizedFallbackGroup`, `lignes 1278-2439`) et marque l'instance avec `isFallback: true`.
- Au lancement de la partie (`src/main.ts:1230-1231`), **100 % des 15 ennemis de l'overworld** sont donc créés avec leurs modèles de secours.

### 3.2. Mécanisme de remplacement à chaud en cours de jeu (`src/main.ts:1068-1091`)

Lorsque `sharedModelRegistry.preload(OVERWORLD_STAGE1_MODELS)` se termine (`src/main.ts:1084-1091`) — ou lorsque `ensureDungeonAssetsLoaded` se termine après l'entrée dans un donjon (`src/main.ts:1068-1075`) — une séquence de **3 frames consécutives** (`runNextFrame`) est déclenchée pendant le gameplay :

1. **Frame $N$ (`worldRenderer.refresh3DModels(engine.state)`, `src/render/worldRenderer.ts:1680-1695`) :**
   - **Si le joueur est en Overworld :** `enqueueOverworldModelRefresh()` (`lignes 1697-1780`) empile des tâches dans `this.pendingModelRefreshTasks`, dépensées ensuite à raison d'un budget `MODEL_REFRESH_FRAME_BUDGET_MS = 2.2` ms par frame dans `worldRenderer.update()` (`lignes 2912-2928`).
   - **Si le joueur est en Donjon (`lignes 1686-1689`) :**
     ```ts
     this.clearZone();
     this.loadZone(targetZone, state);
     ```
     **Détruit et reconstruit intégralement toute la géométrie, les murs, les torches, les coffres et les lumières du donjon en une seule frame synchrone.**
2. **Frame $N+1$ (`entityRenderer.refresh3DModels(engine.state)`, `src/render/entityRenderer.ts:1524-1534`) :**
   ```ts
   public refresh3DModels(state: GameState): void {
     this.rebuildCompanion3DModel();
     for (const vis of this.enemies.values()) {
       this.disposeEnemyVisual(vis);
     }
     this.enemies.clear();
     this.updateEnemies(state, 0);
   }
   ```
   - Contrairement à `WorldRenderer` (qui étale le remplacement des décors d'overworld via `pendingModelRefreshTasks`), **`EntityRenderer.refresh3DModels` ne possède aucun étalement (throttling) :**
   - Il détruit (`disposeEnemyVisual`) **tous les ennemis actifs de la zone** d'un seul coup, vide `this.enemies`, puis appelle `this.updateEnemies(state, 0)` qui **ré-instancie synchronement les 15 ennemis de Félingard (ou les 9 à 12 ennemis du donjon) dans la même frame**, avant que la frame normale n'appelle une seconde fois `entityRenderer.update(engine.state, frameDt)` quelques millisecondes plus tard !
   - Dans cette même Frame $N+1$ (`src/main.ts:1087`), toutes les scènes de `OVERWORLD_STAGE1_MODELS` sont poussées dans `sceneManager.enqueueTextureWarmup(...)`.
3. **Frame $N+2$ (`sceneManager.compileShadersAsync()`, `src/render/sceneManager.ts:849-865`) :**
   - Appelle `renderer.compileAsync(this.scene, this.camera)` (ou `renderer.compile(this.scene, this.camera)` en fallback synchrone) sur la scène complète contenant désormais tous les nouveaux matériaux PBR et `SkinnedMesh`.

---

## 4. Coût d'instanciation visuelle, `AnimationMixer` et double clonage de matériaux

Lors de chaque appel à `EntityRenderer.createEnemyVisual(enemy)` (`src/render/entityRenderer.ts:1064-1402`), les opérations suivantes sont exécutées pour **chaque ennemi** :

### 4.1. Clonage du squelette et premier clonage des matériaux (`ModelRegistry.instantiate`, `src/render/modelRegistry.ts:2471-2562`)
- **Ligne 2497 :** `const cloned = SkeletonUtils.clone(template.root) as THREE.Group;`
  Clone récursivement toute la hiérarchie `Object3D`, les `Bone`s (24 os pour le loup, 18 os pour le slime, 165 os pour le gobelin, 252 os pour le dragon) et recalcule les liaisons `SkinnedMesh` / `Skeleton`.
- **Lignes 2500–2517 :** Comme `createEnemyVisual` passe `tintHex` et `emissiveHex` (`entityRenderer.ts:1166-1168`), `shouldCloneMat` vaut `true`. `instantiate` parcourt tout l'arbre `cloned` et **clone une première fois chaque matériau PBR** (`m.clone()` aux `lignes 2512-2514`).
- **Lignes 2519–2521 :** Pour chaque `SkinnedMesh`, force `child.frustumCulled = false`.
- **Ligne 2551 :** Crée une instance `new THREE.AnimationMixer(cloned)` car `template.animations.length > 0` ou `options.createMixerIfAnimated` est actif.

### 4.2. Second clonage redondant des matériaux (`collectClonedStandardMaterials`, `src/render/entityRenderer.ts:297-319, 1179`)
- Immédiatement après le retour de `sharedModelRegistry.instantiate(...)`, la ligne 1179 de `entityRenderer.ts` exécute :
  ```ts
  const standardMaterials = collectClonedStandardMaterials(modelRoot);
  ```
- Dans `collectClonedStandardMaterials` (`lignes 297-319`), le code traverse une nouvelle fois `modelRoot` et exécute **`mesh.material.clone()` une seconde fois sur chaque `MeshStandardMaterial`** (`lignes 302, 307`), en écrasant le premier clone créé à la ligne 2514 de `modelRegistry.ts` sans appeler `.dispose()` sur ce premier clone.

### 4.3. Recherche des clips d'animation et liaison au `AnimationMixer` (`src/render/entityRenderer.ts:1185-1231`)
- Appelle `sharedModelRegistry.findAnimationClip(spec.key, ...)` jusqu'à **6 fois par ennemi** (`idle`, `move`, `windup`, `attack`, `hurt`, `death`).
- Chaque appel à `findAnimationClip` (`src/render/modelRegistry.ts:2685-2699`) alloue un tableau filtré `clips.filter((c) => c.tracks.length > 0)` et effectue des recherches par expressions/sous-chaînes insensibles à la casse.
- Si `idleClip` est trouvé, `mixer.clipAction(idleClip).play()` construit les `PropertyBinding` et les interpolateurs de pistes du `AnimationMixer`.

### 4.4. Extraction des rigs procéduraux et création de 8 à 9 matériaux auxiliaires par ennemi (`src/render/entityRenderer.ts:1241-1339`)
- **Lignes 1241–1248 :** Appelle `extractSlimeSegmentedRig(modelRoot)`, `extractGoblinSegmentedRig(modelRoot)` ou `extractWolfSegmentedRig(modelRoot)` qui traverse `modelRoot`, alloue des `Map` et clone les quaternions/positions de repos de tous les os.
- **Lignes 1251–1339 :** Crée systématiquement **8 nouveaux `THREE.MeshBasicMaterial` (9 pour un boss)** et **8 à 9 `THREE.Mesh` / `THREE.Group`** dédiés par ennemi :
  1. `shadowMat` (`MeshBasicMaterial`, `ligne 1251`) + `shadow` (`Mesh`, `ligne 1257`)
  2. `frostRingMat` (`MeshBasicMaterial`, `ligne 1265`) + `frostRing` (`Mesh`, `ligne 1272`)
  3. `bossAuraMat` (`MeshBasicMaterial`, `ligne 1283`, si boss) + `bossAura` (`Mesh`, `ligne 1289`)
  4. `hpBgMat` (`MeshBasicMaterial`, `ligne 1303`) + `hpBg` (`Mesh`, `ligne 1308`)
  5. `hpFillMat` (`MeshBasicMaterial`, `ligne 1312`) + `hpFill` (`Mesh`, `ligne 1317`)
  6. **4 × `pipMat`** (`MeshBasicMaterial` dans une boucle `for (let i = 0; i < 4; i++)`, `lignes 1326-1338`) + 4 × `pipMesh` (`Mesh`) pour les icônes de statut.

---

## 5. Coût des rigs procéduraux (`proceduralRigBuilder.ts`)

Le fichier `src/render/proceduralRigBuilder.ts` (4 062 lignes) intervient à deux moments distincts : **lors de la préparation initiale du template GLB** (`prepareTemplate`) et **à chaque frame lors de l'animation** (`EntityRenderer.updateEnemies`).

### 5.1. Coût à la construction du template (`prepareTemplate`, synchrone sur le thread principal)

1. **Loup (`attachProceduralWolfRig`, `lignes 1770-1992` -> `buildSegmentedWolfGeometry`, `lignes 1517-1762`) :**
   - S'exécute sur `public/assets/models/external/enemy_wolf_new.glb` (2 296 sommets, 3 192 triangles).
   - **Étape 1 (Soudure spatiale par chaînes de caractères, `lignes 1561-1579`) :** Parcourt tous les sommets et alloue une chaîne `` `${qx},${qy},${qz}` `` par sommet dans `weldMap = new Map<string, number>()` pour fusionner les coutures UV.
   - **Étape 2 (Graphe d'adjacence par chaînes de caractères, `lignes 1581-1616`) :** Pour chacune des $3 \times 3\,192 = 9\,576$ demi-arêtes, alloue une clé chaîne `` `${cu}_${cv}` `` dans `spatialEdgeMap = new Map<string, number[]>()`, puis effectue un parcours en largeur (BFS) pour isoler la composante connexe principale.
   - **Étape 3 (Classification anatomique et découpe topologique, `lignes 1618-1748`) :** Classifie chaque sommet parmi **24 os** (`classifyWolfVertexBone`, `lignes 1474-1515`), duplique les sommets aux frontières de segments (`getOrCopyVertexForSegment`) et génère procéduralement des calottes sphériques volumétriques (`joint caps`, `lignes 1679-1748`) pour fermer les articulations, portant le maillage à **2 679 sommets et 3 868 triangles**.
   - **Étape 4 :** Construit un nouveau `THREE.SkinnedMesh`, 24 `THREE.Bone`s et appelle `skeleton.calculateInverses()`.
   - **Coût mesuré :** **22,10 ms** de blocage CPU synchrone et **+10 452,9 Ko (~10,45 Mo)** d'allocations heap temporaires.
2. **PNJ Mai (`attachProceduralMaiRig`, `lignes 3127-3305` -> `buildSegmentedMaiGeometry`, `lignes 2875-3119`) :**
   - Applique le même algorithme de soudure par clés `string`, BFS d'adjacence et découpe topologique avec génération de calottes articulaires sur `public/assets/models/external/npc_start_mai.glb` (**17 310 sommets**, **33 344 triangles**, soit **100 032 demi-arêtes** converties en chaînes `` `${cu}_${cv}` `` !).
   - **Coût mesuré :** **286,60 ms** de blocage CPU synchrone (plus **52,71 ms** de parsing GLB et **15,36 ms** de calcul de `Box3` skinnée, soit **354,67 ms** au total sur une seule frame) et **+41 378,2 Ko (~41,38 Mo)** d'allocations heap !
3. **Slime (`attachProceduralSlimeRig`, `lignes 122-361`) :**
   - S'exécute sur `public/assets/models/external/enemy_slime_new.glb` (878 sommets, 1 520 triangles répartis sur 2 maillages).
   - Crée 9 os hydrostatiques (`slime_root`, `slime_base_rim`, `slime_belly`, `slime_mid_body`, `slime_crown`, `slime_cheek_l`, `slime_cheek_r`, `slime_front_lip`, `slime_back_tail`).
   - Pour chaque sommet (`lignes 262-336`), alloue un tableau `layers` de 5 objets `{ idx, w }` et exécute `layers.sort((a, b) => b.w - a.w)` (`ligne 324`) pour calculer les poids `skinIndex` et `skinWeight`.
   - **Coût mesuré :** **5,05 ms** de blocage CPU synchrone et **+2 709,2 Ko (~2,71 Mo)** d'allocations heap.

### 5.2. Coût par frame lors de la mise à jour des rigs (`src/render/entityRenderer.ts:3091-3121`)

À chaque frame, pour chaque ennemi non filtré par le culling :
- **Loup (`updateWolfSegmentedRig`, `src/render/proceduralRigBuilder.ts:2079-2605`) :**
  - Évalue l'état (`idle`, `chase`, `windup`, `attack`, `recover`, `staggered`, `dead`), les courbes d'attaque (`smoothstep`, `Math.sin`, `Math.cos`, `Math.exp`, `Math.pow`) et appelle `poseWolfBone` (`lignes 2046-2069`) **24 fois par loup et par frame**.
  - Chaque appel à `poseWolfBone` calcule `_euler.set(rx, ry, rz, 'XYZ')`, `_quat.setFromEuler(_euler)`, `bone.quaternion.copy(restQuat).multiply(_quat)` et `bone.position.set(...)`, ce qui invalide les matrices locales des 24 os et impose leur recalcul lors de `updateMatrixWorld()` avant l'upload de la matrice d'os WebGL.
- **Slime (`updateSlimeSegmentedRig`, `src/render/proceduralRigBuilder.ts:422-1085`) :**
  - Évalue la propagation d'onde hydrostatique, appelle `poseSlimeBone` et `scaleSlimeBone` sur les **9 os** (`lignes 392-420`), met à jour la position/rotation du noyau interne (`rig.coreMesh`) et des yeux (`rig.eyeMeshes`), et modifie dynamiquement `mat.roughness`, `mat.metalness`, `mat.emissiveIntensity` (`entityRenderer.ts:3234-3239`).
- **Gobelin (`updateGoblinSegmentedRig`, `src/render/proceduralRigBuilder.ts:1205-1467`) :**
  - Appelle `poseBone` sur **19 os articulés** par gobelin et par frame.

---

## 6. Calculs par ennemi et par frame (IA, collisions et répulsion $O(N^2)$)

### 6.1. Opérations exécutées par ennemi à chaque frame dans `updateEnemies` (`src/game/enemyAI.ts:1061-1498`)

Pour chacun des $N$ ennemis présents dans `state.enemies` :
1. **Mise à jour des timers et statuts (`lignes 1152-1231`) :**
   - Décrémentation de `slowTimer`, `hitFlashTimer`, `attackCooldown`.
   - Appel à `tickStatusEffects(enemy, dt, events, enemy.id)` (`src/game/combat.ts:472-558`) : parcourt `enemy.activeStatuses`, applique les ticks de dégâts de brûlure/poison (et émet un événement `damage_number` + `hit_enemy` à chaque tick) et filtre les statuts expirés.
   - Gestion de la jauge de `stagger` (`lignes 1213-1226`).
2. **Intégration et amortissement du knockback (`lignes 1234-1244`) :**
   - Si $|knockbackVx| > 0.05$ ou $|knockbackVz| > 0.05$, appelle **`resolvePos(...)`** à chaque frame tant que le recul n'est pas amorti (`Math.exp(-10 * dt)`).
3. **Machine à états et déplacements (`lignes 1246-1476`) :**
   - Calcul de `distToPlayer = dist(enemy.x, enemy.z, player.x, player.z)`.
   - **Cas critique en état `'idle'` (`lignes 1321-1337`) :** Même si le joueur est très loin (`distToPlayer > aggroRange`), le code calcule `dHome = dist(enemy.x, enemy.z, enemy.homeX, enemy.homeZ)`. Si `dHome > 0.6`, l'ennemi en `'idle'` calcule `normalize(...)` et appelle **`resolvePos(...)`** à chaque frame pour rentrer vers son point de spawn.
   - **En état `'chase'` (`lignes 1344-1391`) :** Si `distToPlayer > def.attackRange`, déplace l'ennemi vers le joueur et appelle **`resolvePos(...)`** à chaque frame. Si `distToPlayer <= def.attackRange` et `attackCooldown <= 0`, sélectionne un pattern (`pickNextPattern`, `lignes 533-568`), passe en `'windup'` et appelle `spawnTelegraphsForPattern` (`lignes 570-895`).
   - **En état `'windup'` (`lignes 1393-1417`) :** Suit l'orientation du joueur ; à l'expiration de `windupTime`, passe en `'attack'` et exécute `executeEnemyPatternAttack` (`lignes 897-980`).
   - **En état `'attack'` (`lignes 1419-1461`) :** Si le pattern possède une fente avant (`activeLungeDist > 0`, ex. loup ou slime), déplace l'ennemi à chaque frame de la fente et appelle **`resolvePos(...)`**.

### 6.2. Coût détaillé d'une vérification de collision (`resolvePos` -> `resolvePositionInCurrentZone`, `src/game/gameEngine.ts:3135-3256`)

Chaque appel à `resolvePos(x, z, radius)` dans `enemyAI.ts:1076-1085` exécute :
1. **`GameEngine.resolvePositionInCurrentZone(x, z, radius)` (`src/game/gameEngine.ts:3135-3256`) :**
   - **En Overworld sur l'île de Félingard (`lignes 3136-3223`) :**
     1. `clampToIsland(x, z, radius + 0.3)` (`ligne 3145`, alloue `{ x, z }`).
     2. Boucle sur les **11 bâtiments** de `OVERWORLD_DATA.buildings` (`lignes 3179-3188`), appelant `resolveCircleCircle` à chaque itération.
     3. Boucle sur tous les **~110 éléments de décor (`OVERWORLD_DATA.props`)** (`lignes 3190-3195`), appelant `resolveCircleCircle` sur chacun des **~65 arbres/rochers `collidable: true`**.
     4. Appelle `resolveCircleAABB` contre `VILLAGE_SAFE_ZONE` (`lignes 3209-3217`, alloue un objet rectangle `{ minX, maxX, minZ, maxZ }` + le vecteur résultat `{ x, z }`).
     5. Appelle une seconde fois `clampToIsland(pos.x, pos.z, radius + 0.3)` (`ligne 3222`).
   - **En Donjon (`lignes 3225-3255`) :**
     - Exécute **2 passes complètes (`for (let pass = 0; pass < 2; pass++)`)** sur la totalité des murs `def.walls` (`resolveCircleAABB`) et la totalité des piliers `def.pillars` (`resolveCircleCircle`).
2. **Suivi immédiatement en Overworld par `clampOutsideVillage(pos.x, pos.z, radius)` (`src/game/enemyAI.ts:1048-1056, 1081`) :**
   - Ré-alloue un nouvel objet `{ minX, maxX, minZ, maxZ }` et ré-exécute `resolveCircleAABB` contre `VILLAGE_SAFE_ZONE` (alors que `resolvePositionInCurrentZone` vient déjà de le faire aux `lignes 3209-3217` lorsque le joueur n'est pas dans le village).

### 6.3. Complexité quadratique $O(N^2)$ de la répulsion inter-ennemis (`src/game/enemyAI.ts:1478-1495`)

À la fin de `updateEnemies` (`lignes 1478-1495`), une double boucle imbriquée teste toutes les paires d'ennemis vivants :
```ts
for (let i = 0; i < enemies.length; i++) {
  const a = enemies[i];
  if (a.state === 'dead') continue;
  for (let j = i + 1; j < enemies.length; j++) {
    const b = enemies[j];
    if (b.state === 'dead') continue;
    const sep = resolveCircleCircle(a.x, a.z, a.radius, b.x, b.z, b.radius);
    if (sep.x !== 0 || sep.z !== 0) {
      const resA = resolvePos(a.x + sep.x * 0.5, a.z + sep.z * 0.5, a.radius);
      const resB = resolvePos(b.x - sep.x * 0.5, b.z - sep.z * 0.5, b.radius);
      a.x = resA.x;
      a.z = resA.z;
      b.x = resB.x;
      b.z = resB.z;
    }
  }
}
```
- **Nombre de paires testées par frame :** $\frac{N(N-1)}{2}$ appels à `resolveCircleCircle` (soit 10 paires pour 5 ennemis, 45 paires pour 10 ennemis, 105 paires pour 15 ennemis, 300 paires pour 25 ennemis).
- **Amplification quadratique des collisions monde lors des combats :** Dès que $K$ ennemis poursuivent le joueur au corps-à-corps et s'agglutinent autour de lui, leurs rayons se chevauchent (`sep.x !== 0 || sep.z !== 0`). **Pour chaque paire en chevauchement, `resolvePos` est appelé 2 fois** (`resA` et `resB`), déclenchant à chaque fois le balayage complet des 11 bâtiments + 110 props + 2 × `VILLAGE_SAFE_ZONE` (ou 2 passes sur tous les murs/piliers du donjon) !
- **Vérification instrumentée (Section 11) :**
  - Avec **5 ennemis** groupés en combat : **18 appels** à `resolvePositionInCurrentZone` par frame (soit **1 386 tests de collision** cercle-cercle/cercle-AABB par frame).
  - Avec **10 ennemis** groupés en combat : **66 appels** à `resolvePositionInCurrentZone` par frame (soit **5 082 tests de collision** par frame).
  - Avec **15 ennemis** groupés en combat : **144 appels** à `resolvePositionInCurrentZone` par frame (soit **11 088 tests de collision** par frame).
  - Avec **25 ennemis** groupés en combat : **322 appels** à `resolvePositionInCurrentZone` par frame (soit **24 794 tests de collision** par frame).

---

## 7. Allocations mémoire répétées et créations/destructions d'objets Three.js

### 7.1. Allocations d'objets JavaScript à chaque frame dans la physique et l'IA

1. **`resolveCircleCircle` (`src/game/math.ts:83-102`) et `resolveCircleAABB` (`src/game/math.ts:107-143`) :**
   - Retournent systématiquement un nouvel objet littéral `{ x: ..., z: ... }` à chaque invocation, même lorsqu'il n'y a aucune collision (`return { x: 0, z: 0 }`).
   - Sur Félingard, un seul appel à `resolvePos` alloue **~79 objets `{ x, z }` et 2 objets `{ minX, maxX, minZ, maxZ }`**.
   - Lors d'un combat avec 10 ennemis groupés (66 appels à `resolvePos` + 45 tests de paires), **plus de 5 250 objets éphémères `{ x, z }`** sont alloués **par frame** (soit **~315 000 objets par seconde à 60 Hz**, ou **~756 000 objets par seconde à 144 Hz**), alimentant directement le Garbage Collector (jeune génération V8).
2. **`EntityRenderer.updateEnemies` (`src/render/entityRenderer.ts:2681`) :**
   - Alloue un `new Set<string>()` (`activeIds`) à chaque frame.
3. **`FloatingTextManager.update` (`src/render/floatingText.ts:498-537`) :**
   - Pendant les combats, pour chaque chiffre de dégât actif à l'écran (pool jusqu'à 45 éléments DOM), appelle `_projVec.project(camera)` et construit une nouvelle chaîne CSS ``item.el.style.transform = `translate3d(${ screenX.toFixed(1) }px, ${ screenY.toFixed(1) }px, 0) scale(${ scale.toFixed(3) })`;`` ainsi que `item.el.style.opacity = alpha.toFixed(2)` à chaque frame, provoquant des recalculs de style DOM/compositing pendant le combat.

### 7.2. Créations et destructions d'objets Three.js pendant les combats et les spawns

1. **Zones de télégraphe d'attaque ennemie (`EffectsRenderer.updateTelegraphs`, `src/render/effectsRenderer.ts:1129-1289`) :**
   - Lorsqu'un ennemi entre en `'windup'`, `spawnTelegraphsForPattern` (`src/game/enemyAI.ts:570-895`) ajoute une ou plusieurs `TelegraphZone` dans `state.telegraphs`.
   - Dans `EffectsRenderer.updateTelegraphs` (`lignes 1143-1219`), pour chaque nouveau télégraphe :
     - Appelle `createTelegraphMaterial(colorHex, shapeKind)` (`lignes 937-1052`) qui instancie un **`new THREE.ShaderMaterial(...)`** + un `new THREE.MeshBasicMaterial(...)` de bordure + un `new THREE.Group()` + deux `new THREE.Mesh(...)`.
     - Lorsque le télégraphe expire (`lignes 1277-1287`), le `Group` est retiré de la scène et **`vis.fillMat.dispose()` ainsi que `vis.borderMat.dispose()` sont appelés**, détruisant le `ShaderMaterial` et le `MeshBasicMaterial` à la fin de chaque attaque ennemie.
2. **Projectiles ennemis (`EffectsRenderer.updateProjectiles`, `src/render/effectsRenderer.ts:1291-1380`) :**
   - Pour chaque projectile actif non encore représenté, crée un `THREE.Group`, des `THREE.Mesh` et des matériaux dédiés, puis les détruit (`.dispose()`) dès que le projectile touche ou expire (`lignes 1369-1378`).
3. **Mort d'un ennemi ou remplacement `refresh3DModels` (`EntityRenderer.disposeEnemyVisual`, `src/render/entityRenderer.ts:1404-1440`) :**
   - Appelle `vis.mixer.stopAllAction()`, retire `vis.root` de la scène, appelle `.dispose()` sur tous les `MeshStandardMaterial` clonés de l'ennemi et appelle `.dispose()` sur les 8 à 9 `MeshBasicMaterial` auxiliaires (`shadow`, `frostRing`, `bossAura`, `hpBg`, `hpFill`, 4 × `statusPips`).
4. **Sauvegarde synchrone `localStorage` au milieu de la frame de combat lors de la mort d'un ennemi (`GameEngine.handleEnemyKilled`, `src/game/gameEngine.ts:2733-2843`) :**
   - Lorsqu'un ennemi est tué au combat, si sa mort incrémente le bestiaire pour la première fois (`unlockBestiaryEntry`, `ligne 2736`), fait progresser une quête (`updateQuestProgress`, `lignes 2777-2785`), ouvre un donjon ou tue un boss, la variable `shouldSave` passe à `true` (`lignes 2737, 2758, 2786, 2838`).
   - À la ligne 2840, **`this.saveCurrentGame()` est appelé synchronement au milieu de la frame de combat**, exécutant `JSON.stringify` sur l'état de sauvegarde et `window.localStorage.setItem(...)` sur le thread principal.

---

## 8. Systèmes actifs pour les ennemis hors écran (IA, rigs et `frustumCulled = false`)

### 8.1. Simulation IA et collisions (`src/game/enemyAI.ts`)
- **Aucun culling par distance ou frustum n'existe dans `updateEnemies` (`src/game/enemyAI.ts:1061-1498`).**
- 100 % des ennemis de la zone active (`state.enemies`) exécutent leur logique de timers, de statuts, de retour au camp (`dHome > 0.6` avec collisions complètes `resolvePos`) et participent à la double boucle $O(N^2)$ de répulsion à chaque frame, quelle que soit leur distance au joueur.

### 8.2. Instanciation visuelle et mise à jour des animations hors écran (`src/render/entityRenderer.ts:2696-2725`)
1. **Instanciation avant le test de distance (`lignes 2699-2703`) :**
   - `this.createEnemyVisual(enemy)` est exécuté aux `lignes 2700-2703`, **avant** le test de culling par distance situé à la `ligne 2716`. Tous les ennemis de l'île ou du donjon subissent donc immédiatement le clonage `SkeletonUtils.clone`, le double clonage de matériaux et la création d'`AnimationMixer`, même s'ils sont à l'autre bout de la carte.
2. **Rayon de culling en Overworld trop large par rapport au champ de vision caméra (`lignes 2713-2725`) :**
   - En Overworld (`state.zoneId === 'overworld' && !enemy.isBoss`), un ennemi n'est masqué (`vis.root.visible = false` et `continue`) que si `distFocusSq > 3600`, soit une distance supérieure à **60 unités**.
   - Or, la caméra diorama (FOV 36°, distance ~24–28 unités) couvre un rayon visible à l'écran d'environ **22 à 30 unités**. Tous les ennemis situés entre **30 et 60 unités** du joueur sont **hors écran**, mais restent `vis.root.visible = true` et exécutent à chaque frame leur `AnimationMixer` et leur rig procédural (`updateWolfSegmentedRig` / `updateSlimeSegmentedRig` / `updateGoblinSegmentedRig`).
3. **Absence totale de culling par distance en Donjon (`ligne 2716`) :**
   - La condition ligne 2716 est :
     ```ts
     if (state.zoneId === 'overworld' && !enemy.isBoss && distFocusSq > 3600)
     ```
   - **Dans tous les donjons (`state.zoneId !== 'overworld'`), cette condition est toujours fausse.** Par conséquent, **100 % des ennemis d'un donjon** (y compris ceux situés dans les salles les plus éloignées, totalement hors écran) exécutent à chaque frame :
     - `vis.mixer.update(dt)` (`ligne 3052`)
     - `updateSlimeSegmentedRig` / `updateGoblinSegmentedRig` / `updateWolfSegmentedRig` (`lignes 3091-3121`)
     - Mise à jour des couleurs/émissifs des matériaux PBR (`lignes 3219-3239`)
     - Mise à jour des barres de vie et des 4 icônes de statut (`lignes 3313-3345`).

### 8.3. Désactivation du Frustum Culling Three.js sur tous les `SkinnedMesh` (`src/render/modelRegistry.ts:2519-2521`)
- Dans `ModelRegistry.instantiate` (`src/render/modelRegistry.ts:2519-2521`), ainsi que dans `attachProceduralSlimeRig` (`proceduralRigBuilder.ts:352`), `attachProceduralWolfRig` (`ligne 1986`) et `attachProceduralMaiRig` (`ligne 3299`), le code configure systématiquement :
  ```ts
  if ((child as THREE.SkinnedMesh).isSkinnedMesh) {
    child.frustumCulled = false;
  }
  ```
- **Conséquence directe sur le pipeline GPU/CPU Three.js :** Tant que `vis.root.visible` vaut `true` (c'est-à-dire pour tout ennemi à moins de 60 unités en overworld, et pour **tous les ennemis sans exception en donjon**), Three.js ne teste jamais si le `SkinnedMesh` est dans le frustum de la caméra. Chaque `SkinnedMesh` d'ennemi hors écran est soumis au GPU dans **chacune des passes de rendu de la frame** :
  1. La passe d'ombre directionnelle `dirLight` (Shadow Map 2048×2048).
  2. La passe géométrique Normales + Profondeur du `DioramaSSAOPass` (si activé).
  3. La passe de rendu principale `RenderPass`.

---

## 9. Répartition réelle entre Web Workers et Thread Principal

### 9.1. Inspection de `src/render/workerBridge.ts` et `src/workers/worldSimulationWorker.ts`

Le worker `worldSimulationWorker.ts` (132 lignes) et son pont `WorldWorkerBridge` (`workerBridge.ts`, 130 lignes) définissent deux types de requêtes :

1. **`'scatter_chunk'` (`requestChunkScatter`, `workerBridge.ts:64-85` -> `computeChunkScatterSync`, `worldSimulationWorker.ts:56-79`) :**
   - Appelé uniquement lors de la génération initiale de l'overworld (`WorldRenderer.scheduleWorkerIslandScatter`, `src/render/worldRenderer.ts:2821-2843`) pour générer 22 à 42 positions aléatoires de touffes d'herbe/fleurs par île via un tableau transférable `Float32Array`.
   - *(Note factuelle sur le code : `worldSimulationWorker.ts:62` renvoie un `Float32Array` de stride 6 (`count * 6` : `x, z, rotY, scale, variantIndex, tintFactor`), tandis que le callback de réception dans `worldRenderer.ts:2850-2853` le lit avec un stride de 5 (`Math.floor(raw.length / 5)` et `base = i * 5`), décalant la lecture des coordonnées).*
2. **`'step_distant_patrols'` (`requestDistantPatrols`, `workerBridge.ts:87-109` -> `computeDistantPatrolsSync`, `worldSimulationWorker.ts:81-98`) :**
   - **Cette méthode n'est appelée nulle part dans le projet.** Une recherche exhaustive dans `src/` confirme que `requestDistantPatrols` est uniquement définie dans `src/render/workerBridge.ts:87` et n'a aucun appelant dans `GameEngine`, `enemyAI`, `WorldRenderer`, `EntityRenderer` ou `main.ts`.

### 9.2. Synthèse de la répartition des tâches

| Tâche / Système | Exécuté dans `worldSimulationWorker` | Exécuté sur le Thread Principal |
| :--- | :---: | :---: |
| Calcul initial de 22–42 positions de scatter floral par île (`scatter_chunk`) | **Oui** | Fallback si Worker indisponible |
| Décompression binaire Meshopt des `.glb` (si compressés Meshopt) | **Oui** (`MeshoptDecoder` worker) | Coordination |
| Patrouilles / déplacements des ennemis distants (`step_distant_patrols`) | **Non** (code mort non appelé) | **100 % sur le thread principal** |
| IA ennemie (`updateEnemies`), machine à états, timers, statuts | Non | **100 % sur le thread principal** |
| Collisions ennemis/décors (`resolvePositionInCurrentZone`) et répulsion $O(N^2)$ | Non | **100 % sur le thread principal** |
| Parsing JSON/buffers `GLTFLoader` et création des graphes `Object3D` | Non | **100 % sur le thread principal** |
| Découpe topologique et soudure des rigs (`attachProcedural*Rig`) | Non | **100 % sur le thread principal** |
| Redimensionnement Canvas 2D des textures > 2048 px (`clampOversizedEmbeddedTexture`) | Non | **100 % sur le thread principal** |
| Calcul CPU de `Box3` skinnée (`applyBoneTransform` sur 1 200 sommets) | Non | **100 % sur le thread principal** |
| Clonage `SkeletonUtils.clone`, double clonage matériaux, `AnimationMixer` | Non | **100 % sur le thread principal** |
| Animation par frame (`mixer.update` + `update*SegmentedRig` 24/19/9 os) | Non | **100 % sur le thread principal** |

---

## 10. Superposition d'opérations lourdes simultanées (Spawn, Exploration, Combat)

L'inspection du code confirme que plusieurs opérations coûteuses se déclenchent simultanément dans trois situations précises :

### 10.1. Superposition n°1 : Fin d'un chargement GLB (Vague 1, Vague 2 ou Donjon) pendant l'exploration ou un combat
Lorsqu'un fichier `.glb` se termine en arrière-plan pendant que le joueur se déplace ou combat (`src/render/modelRegistry.ts:2628`) :
1. `GLTFLoader.parse` termine la construction des buffers et des matériaux sur le thread principal (**jusqu'à 298,48 ms** pour `enemy_skeleton_crossbow.glb`, **144,87 ms** pour `boss_rat_king_new.glb`, **101,66 ms** pour `enemy_goblin_new.glb`).
2. Dans la même tâche synchrone, `prepareTemplate` exécute `attachProceduralMaiRig` (**286,60 ms**) ou `attachProceduralWolfRig` (**22,10 ms**), le redimensionnement Canvas 2D éventuel (`clampOversizedEmbeddedTexture`) et la boucle CPU `applyBoneTransform` (**jusqu'à 15,36 ms**).
3. Dès la fin du lot (`src/main.ts:1068-1091`), `refresh3DModels` détruit simultanément les 15 ennemis actifs et les ré-instancie tous dans la même frame (**11,19 ms en moyenne, pics à 30,19 ms**), tout en injectant leurs textures dans `enqueueTextureWarmup` (4 appels `renderer.initTexture` par frame) et en appelant `compileShadersAsync()` à la frame suivante.

### 10.2. Superposition n°2 : Entrée dans un donjon (`zone_transition`)
Lorsqu'un joueur franchit l'entrée d'un donjon (`src/main.ts:1160-1166`) :
1. `worldRenderer.loadZone` construit tous les murs, sols, piliers, torches et coffres du donjon.
2. À la première frame, `EntityRenderer.updateEnemies` appelle `createEnemyVisual` pour **100 % des ennemis du donjon en une seule frame** (car aucun culling par distance n'existe avant `createEnemyVisual`).
3. Simultanément, `ensureDungeonAssetsLoaded` (`src/main.ts:1048-1078`) lance le téléchargement/parsing de `neededModels` avec `concurrency = 3`.
4. Dès que ces modèles finissent de charger (quelques dixièmes de seconde à quelques secondes après l'entrée dans le donjon, souvent pendant le premier combat), `worldRenderer.refresh3DModels` exécute **`this.clearZone(); this.loadZone(...)`** (`src/render/worldRenderer.ts:1687-1688`), détruisant et reconstruisant **tout le donjon**, puis à la frame suivante `entityRenderer.refresh3DModels` détruit et reconstruit **tous les ennemis du donjon** !

### 10.3. Superposition n°3 : Engagement d'un combat multi-ennemis et élimination
Lorsque plusieurs ennemis convergent vers le joueur et attaquent simultanément :
1. **Explosion des appels à `resolvePositionInCurrentZone` :** Le regroupement des ennemis au contact active la branche de chevauchement de la boucle $O(N^2)$ (`src/game/enemyAI.ts:1485-1493`), faisant passer le nombre de balayages complets de collisions monde de **1 par ennemi en mouvement** à **$N + 2 \times K_{paires}$** (ex. **66 balayages complets par frame** pour 10 ennemis, **144 balayages** pour 15 ennemis) et générant des milliers d'allocations `{ x, z }` par frame.
2. **Création dynamique de `ShaderMaterial` pour les télégraphes :** Chaque ennemi entrant en `'windup'` déclenche `createTelegraphMaterial` (`new THREE.ShaderMaterial` + `new THREE.MeshBasicMaterial` dans `src/render/effectsRenderer.ts:937-1052`), puis `.dispose()` à la fin du windup.
3. **Rafale d'événements à l'impact d'une attaque joueur (`executeMeleeAttack` / `castSpell`) :** Un coup touchant $M$ ennemis émet simultanément `melee_swing` + $M \times$ `hit_enemy` + $M \times$ `damage_number` + $M \times$ `mp_gain` + `status_applied` + `stagger_break`, ce qui déclenche dans la même frame :
   - La mutation des couleurs/émissifs de tous les matériaux PBR des $M$ ennemis (`entityRenderer.ts:3219-3239`).
   - L'émission de multiples systèmes de particules et flipbooks (`effectsRenderer.ts`).
   - La mutation des classes et styles DOM dans `FloatingTextManager` (`floatingText.ts:269-319`).
   - Si l'un des ennemis meurt et débloque une entrée du bestiaire ou avance une quête (`handleEnemyKilled`, `gameEngine.ts:2840`), **une sérialisation synchrone `JSON.stringify` + `localStorage.setItem`** bloque le thread principal au milieu de la frame d'impact.

---

## 11. Mesures instrumentées par scénario (Temps CPU et Allocations)

Les mesures ci-dessous ont été réalisées par instrumentation directe des modules réels du projet (`src/game/gameEngine.ts`, `src/game/enemyAI.ts`, `src/render/modelRegistry.ts`, `src/render/proceduralRigBuilder.ts`, et des fichiers binaires `.glb` de `public/assets/models/`) via `performance.now()` et `process.memoryUsage().heapUsed` sur 300 frames par scénario (et 20 à 50 répétitions pour les opérations de chargement/spawn).

### 11.1. Coût mesuré du chargement GLB et de `prepareTemplate` (Thread Principal)

| Modèle (`ModelKey`) | Fichier GLB réellement chargé | Taille | Sommets (Avant → Après Rig) | Triangles (Avant → Après Rig) | Os | Parsing GLB (`ms`) | `attachProcedural*Rig` (`ms`) | `Box3` CPU Skinning (`ms`) | **Total Synchrone (`ms`)** | **Allocation Heap Rig (`Ko`)** |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `char_npc_start_mai` | `external/npc_start_mai.glb` | 3 034,2 Ko | 17 310 → 18 632 | 33 344 → 36 748 | 20 | 52,71 ms | **286,60 ms** | 15,36 ms | **354,67 ms** | **+41 378,2 Ko** |
| `char_enemy_skeleton_crossbow` | `characters/enemy_skeleton_crossbow.glb` | 4 713,9 Ko | 5 259 | 5 278 | 328 | **298,48 ms** | 0,00 ms | 1,80 ms | **300,28 ms** | +0,5 Ko |
| `char_boss_rat_king_new` | `external/boss_rat_king_new.glb` | 12 424,4 Ko | 37 415 | 64 611 | 0 | **144,87 ms** | 0,00 ms | 0,26 ms | **145,13 ms** | +3,7 Ko |
| `char_enemy_goblin_new` | `external/enemy_goblin_new.glb` | 7 667,7 Ko | 4 499 | 7 528 | 165 | **101,66 ms** | 0,00 ms | 4,96 ms | **106,62 ms** | +0,4 Ko |
| `char_boss_dragon_new` | `external/boss_dragon_new.glb` | 7 398,0 Ko | 12 390 | 19 436 | 252 | **76,46 ms** | 0,00 ms | 1,10 ms | **77,56 ms** | +0,5 Ko |
| `char_enemy_ice_golem` | `external/enemy_ice_golem.glb` | 4 384,0 Ko | 4 633 | 7 877 | 63 | **64,11 ms** | 0,00 ms | 2,01 ms | **66,12 ms** | +0,4 Ko |
| `char_enemy_mimic` | `external/enemy_mimic.glb` | 4 334,7 Ko | 3 375 | 4 886 | 40 | **58,04 ms** | 0,00 ms | 1,45 ms | **59,49 ms** | +0,7 Ko |
| `char_enemy_wolf` | `external/enemy_wolf_new.glb` | 728,8 Ko | 2 296 → 2 679 | 3 192 → 3 868 | 24 | 4,67 ms | **22,10 ms** | 1,25 ms | **28,02 ms** | **+10 452,9 Ko** |
| `char_enemy_slime_new` | `external/enemy_slime_new.glb` | 85,8 Ko | 878 → 878 | 1 520 → 1 520 | 18 | 7,84 ms | **5,05 ms** | 4,32 ms | **17,21 ms** | **+2 709,2 Ko** |

> **Constat factuel :** Chacun de ces modèles dépasse à lui seul le budget d'une frame à 144 FPS (**6,94 ms**) de **2,5× à 51×** lorsqu'il finit de charger en arrière-plan.

### 11.2. Décomposition du coût de création d'un visuel ennemi (`createEnemyVisual`)

Mesures sur 50 instanciations successives d'un loup (`char_enemy_wolf`) :

| Sous-opération dans `createEnemyVisual` | Moyenne (`µs`) | Médiane P50 (`µs`) | P95 (`µs`) | Max (`µs`) |
| :--- | :---: | :---: | :---: | :---: |
| `SkeletonUtils.clone(template.root)` | 1 862,82 µs | 1 473,30 µs | 3 033,84 µs | 6 894,34 µs |
| Double clonage des matériaux PBR (`instantiate` + `collectClonedStandardMaterials`) | 133,70 µs | 108,67 µs | 261,37 µs | 292,63 µs |
| Création `new THREE.AnimationMixer(cloned)` | 26,12 µs | 12,89 µs | 123,48 µs | 220,56 µs |
| Extraction du rig `extractWolfSegmentedRig(cloned)` (24 os) | 67,43 µs | 47,07 µs | 207,36 µs | 552,30 µs |
| Création des 8 `THREE.MeshBasicMaterial` auxiliaires (ombre, givre, PV, pips) | 74,02 µs | 58,26 µs | 145,41 µs | 254,13 µs |

### 11.3. Comparaison des 6 scénarios demandés (Temps CPU par frame et Allocations)

| Scénario | Nb Ennemis | Appels `resolvePos` / frame | Temps CPU IA + Collisions (Moy / P95 / Max) | Temps CPU Rigs + Matrices 3D (Moy / P95 / Max) | **Temps CPU Total / frame (Moy / P95 / Max)** | Allocations `{x,z}` / frame (Collisions) | Delta Heap mesuré |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **1. Un ennemi immobile** (`idle` au camp, `dHome <= 0.6`) | 1 | 0 | 13,82 µs / 17,35 µs / 1 397,23 µs | 39,96 µs / 93,93 µs / 2 162,41 µs | **53,78 µs / 107,32 µs / 3,56 ms** | 0 objet | +11,4 Ko / frame |
| **2. Un ennemi en patrouille / retour camp** (`idle` avec `dHome > 0.6`) | 1 | 1 | 36,97 µs / 85,88 µs / 993,94 µs | 29,08 µs / 45,13 µs / 2 908,89 µs | **66,05 µs / 120,69 µs / 2,93 ms** | ~79 objets | ~15,2 Ko / frame (collecté GC) |
| **3. Un ennemi en poursuite** (`chase` actif) | 1 | 1 | 23,84 µs / 39,92 µs / 130,20 µs | 16,68 µs / 29,54 µs / 358,85 µs | **40,52 µs / 90,62 µs / 0,38 ms** | ~79 objets | +30,4 Ko / frame |
| **4. Un ennemi en combat** (`windup` + `spawnTelegraphsForPattern`) | 1 | 0 à 1 | 14,58 µs / 21,97 µs / 742,46 µs | 14,29 µs / 21,58 µs / 149,32 µs | **28,87 µs / 43,35 µs / 0,80 ms** | 0 à 79 objets (+1 `TelegraphZone`) | +10,7 Ko / frame |
| **5a. Plusieurs ennemis en combat (5 ennemis groupés)** | 5 | **18** | 102,81 µs / 184,44 µs / 990,74 µs | 57,73 µs / 112,94 µs / 902,18 µs | **160,53 µs / 281,99 µs / 1,11 ms** | **~1 432 objets** | GC actif (-14,5 Mo sur 300 frames) |
| **5b. Plusieurs ennemis en combat (10 ennemis groupés)** | 10 | **66** | 232,17 µs / 409,57 µs / 1 087,46 µs | 81,45 µs / 140,90 µs / 686,65 µs | **313,61 µs / 544,81 µs / 1,19 ms** | **~5 259 objets** | GC actif |
| **5c. Plusieurs ennemis en combat (15 ennemis groupés)** | 15 | **144** | 458,02 µs / 623,68 µs / 1 568,20 µs | 99,72 µs / 139,21 µs / 481,74 µs | **557,75 µs / 739,67 µs / 1,71 ms** | **~11 481 objets** | +39,7 Ko / frame (+11,9 Mo / 300 f) |
| **5d. Plusieurs ennemis en combat (25 ennemis groupés)** | 25 | **322** | 1 082,63 µs / 1 487,44 µs / 2 109,84 µs | 196,83 µs / 285,87 µs / 450,18 µs | **1 279,46 µs / 1 727,58 µs / 2,40 ms** | **~25 738 objets** | GC actif |
| **6a. Apparition simultanée de 1 ennemi** (`createEnemyInstance` + `createEnemyVisual`) | 1 | — | — | — | **1,48 ms (P95 : 9,38 ms / Max : 9,38 ms)** | — | **+367,3 Ko** |
| **6b. Apparition simultanée de 5 ennemis** (ex. camp / île secondaire) | 5 | — | — | — | **5,33 ms (P95 : 13,60 ms / Max : 13,60 ms)** | — | **+1 610,1 Ko** |
| **6c. Apparition simultanée de 15 ennemis** (île de Félingard) | 15 | — | — | — | **14,17 ms (P95 : 32,25 ms / Max : 32,25 ms)** | — | **+4 667,9 Ko** |
| **6d. Apparition simultanée de 38 ennemis** (totalité des spawns overworld) | 38 | — | — | — | **31,99 ms (P95 : 42,31 ms / Max : 42,31 ms)** | — | **+4 189,4 Ko** |
| **6e. `entityRenderer.refresh3DModels` sur 15 ennemis** (destruction + recréation en 1 frame) | 15 | — | — | — | **11,19 ms (P95 : 30,19 ms / Max : 30,19 ms)** | — | **~4,6 Mo** recyclés |

### 11.4. Analyse factuelle des écarts entre les scénarios

1. **Différence entre un ennemi immobile (Scénario 1) et un ennemi en retour de camp / poursuite (Scénarios 2 & 3) :**
   - Tant qu'un ennemi est à moins de 0,6 unité de son point `home` (`Scenario 1`), `resolvePos` n'est pas appelé (13,82 µs d'IA). Dès que `dHome > 0.6` (`Scenario 2`), même en état `'idle'` hors de vue du joueur, `resolvePos` est exécuté à chaque frame, multipliant le temps CPU IA par **2,67×** (36,97 µs) et allouant ~79 objets `{ x, z }` par frame.
2. **Passage de 1 ennemi en combat (Scénario 4) à plusieurs ennemis en combat (Scénario 5) :**
   - Pour 1 ennemi, le coût IA + Rig est de **28,87 µs** en moyenne (0,4 % du budget d'une frame à 144 Hz).
   - Lorsque $N$ ennemis sont groupés en combat (Scénario 5), le coût IA ne croît pas linéairement mais **quadratiquement ($O(N^2)$)** à cause de la boucle de répulsion (`src/game/enemyAI.ts:1478-1495`) qui appelle deux fois `resolvePositionInCurrentZone` par paire d'ennemis en contact :
     - De 1 à 5 ennemis : le nombre d'appels à `resolvePos` passe de 1 à **18** par frame.
     - De 5 à 15 ennemis (3× plus d'ennemis) : le nombre d'appels à `resolvePos` passe de 18 à **144** par frame (**8× plus d'appels**), et le volume d'objets `{ x, z }` alloués passe de ~1 432 à **~11 481 objets par frame** (+11,9 Mo d'allocations heap toutes les 300 frames, déclenchant des pauses régulières de Garbage Collection V8).
3. **Écart majeur entre la mise à jour par frame (Scénarios 1 à 5) et les événements de spawn / chargement / remplacement 3D (Scénario 6 et Section 11.1) :**
   - La mise à jour purement CPU d'IA + rigs procéduraux pour 15 ennemis en combat prend **0,56 ms** en moyenne (pics à **1,71 ms** lors des collectes GC), ce qui reste inférieur au budget de **6,94 ms** à 144 FPS.
   - En revanche, les opérations ponctuelles déclenchées sur le thread principal lors de l'apparition, du chargement différé ou du remplacement de modèles dépassent systématiquement le budget de 6,94 ms :
     - **Apparition simultanée / `refresh3DModels` de 15 ennemis :** **11,19 ms à 14,17 ms** en moyenne, avec un P95 à **30,19 ms – 32,25 ms** (soit 2 à 5 frames sautées à 144 Hz).
     - **Fin de chargement d'un modèle différé (Vague 1 / Vague 2 / Donjon) :** **28,02 ms** (`char_enemy_wolf`), **59,49 ms** (`char_enemy_mimic`), **66,12 ms** (`char_enemy_ice_golem`), **77,56 ms** (`char_boss_dragon_new`), **106,62 ms** (`char_enemy_goblin_new`), **145,13 ms** (`char_boss_rat_king_new`), **300,28 ms** (`char_enemy_skeleton_crossbow`) et **354,67 ms** (`char_npc_start_mai`).

---

## 12. Distinction stricte : Problèmes confirmés vs Hypothèses

### 12.1. Problèmes factuellement confirmés par le code et les mesures

1. **Confirmé — Blocages majeurs du thread principal (28 ms à 354 ms) lors du chargement différé des `.glb` et de `prepareTemplate` en cours de jeu :**
   - `src/main.ts:1095-1105` démarre le chargement de 18 modèles lourds (boss, ennemis de donjon) 2,5 secondes après la fin de la Vague 1, pendant que le joueur explore et combat.
   - `src/render/modelRegistry.ts:2713-2873` exécute sur le thread principal la découpe topologique des rigs (`attachProceduralMaiRig` : **286,60 ms** et **41,4 Mo** d'allocations ; `attachProceduralWolfRig` : **22,10 ms** et **10,5 Mo** d'allocations), le redimensionnement Canvas 2D des textures > 2048 px (`clampOversizedEmbeddedTexture`), et le calcul de `Box3` par skinning CPU sur 1 200 sommets par `SkinnedMesh`.
2. **Confirmé — Destruction et ré-instanciation synchrone de tous les ennemis en une seule frame lors de `entityRenderer.refresh3DModels` (11,19 ms en moyenne, P95 à 30,19 ms) :**
   - `src/render/entityRenderer.ts:1524-1534` détruit tous les ennemis actifs et les recrée immédiatement via `SkeletonUtils.clone` dans la même frame, sans aucun étalement sur plusieurs frames.
   - En donjon, `src/render/worldRenderer.ts:1686-1689` détruit et reconstruit en outre toute la scène du donjon (`this.clearZone(); this.loadZone(...)`) lorsque `ensureDungeonAssetsLoaded` se termine après l'entrée du joueur.
3. **Confirmé — Double clonage redondant de tous les `MeshStandardMaterial` à chaque spawn d'ennemi :**
   - `src/render/modelRegistry.ts:2512-2514` clone une première fois tous les matériaux de l'ennemi, puis `src/render/entityRenderer.ts:307, 1179` (`collectClonedStandardMaterials`) les clone immédiatement une seconde fois sans libérer le premier clone.
4. **Confirmé — Création et destruction (`.dispose()`) de 8 à 9 `MeshBasicMaterial` par ennemi et de `ShaderMaterial` à chaque télégraphe de combat :**
   - `src/render/entityRenderer.ts:1251-1339` alloue 8 à 9 instances distinctes de `MeshBasicMaterial` par ennemi au lieu de partager des matériaux, et `src/render/effectsRenderer.ts:937-1052, 1283-1285` instancie un nouveau `THREE.ShaderMaterial` à chaque télégraphe d'attaque ennemie puis appelle `.dispose()` à la fin de l'attaque.
5. **Confirmé — Explosion quadratique $O(N^2)$ des balayages de collision monde et des allocations mémoire lors des combats multi-ennemis :**
   - `src/game/enemyAI.ts:1478-1495` appelle deux fois `resolvePositionInCurrentZone` + `clampOutsideVillage` pour chaque paire d'ennemis en chevauchement (jusqu'à **144 balayages complets et ~11 481 objets `{ x, z }` alloués par frame** pour 15 ennemis en mêlée).
6. **Confirmé — Absence totale de culling par distance en donjon et `frustumCulled = false` sur tous les `SkinnedMesh` :**
   - `src/render/entityRenderer.ts:2716` restreint le culling par distance (`distFocusSq > 3600`) uniquement à `state.zoneId === 'overworld'`. En donjon, 100 % des ennemis hors écran mettent à jour leur `AnimationMixer` et leur rig procédural à chaque frame, et leurs `SkinnedMesh` (`frustumCulled = false` à `modelRegistry.ts:2520`) sont dessinés dans toutes les passes de rendu (ombres 2048×2048, SSAO normal/depth, rendu principal).
7. **Confirmé — Le Web Worker de patrouille des ennemis (`requestDistantPatrols` / `'step_distant_patrols'`) n'est jamais appelé :**
   - Défini dans `src/render/workerBridge.ts:87-109` et `src/workers/worldSimulationWorker.ts:81-98`, il n'est invoqué nulle part dans l'application.
8. **Confirmé — Sauvegarde synchrone `JSON.stringify` + `localStorage.setItem` au milieu de la frame de combat lors de la mort d'un ennemi :**
   - `src/game/gameEngine.ts:2733-2843` appelle `this.saveCurrentGame()` synchronement dès que la mort d'un ennemi débloque une entrée du bestiaire ou fait progresser une quête.

### 12.2. Hypothèses (non mesurables hors contexte GPU navigateur)

1. **Hypothèse — Coût exact de compilation de shader WebGL2 sur le driver NVIDIA RTX 5070 lors du premier `createTelegraphMaterial` :**
   - Bien que la création et la destruction d'un `new THREE.ShaderMaterial` à chaque télégraphe d'attaque ennemie (`src/render/effectsRenderer.ts:937-1052`) soient confirmées dans le code, le temps exact passé par le driver WebGL2/ANGLE pour lier ou mettre en cache le programme GLSL lors du premier télégraphe d'un type donné dépend du cache de programmes du navigateur.
2. **Hypothèse — Durée exacte du blocage GPU lors de `renderer.initTexture(tex)` dans `SceneManager.processTextureWarmupQueue` :**
   - Le code confirme que jusqu'à 4 textures par frame sont poussées vers WebGL via `this.renderer.initTexture(tex)` (`src/render/sceneManager.ts:1666, 1694`) dès qu'un modèle `.glb` se termine en arrière-plan. Le temps exact de transfert PCIe / décodage d'image côté navigateur dépend de la résolution des textures embarquées dans chaque fichier `.glb`.
