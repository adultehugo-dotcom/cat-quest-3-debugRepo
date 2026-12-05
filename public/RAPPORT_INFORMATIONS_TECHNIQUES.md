# RAPPORT D'EXTRACTION TECHNIQUE — LES CHRONIQUES DE FÉLINGARD

**Projet :** `cat-quest-3d-felingard` (*Les Chroniques de Félingard*)
**Version déclarée (`package.json`) :** `1.0.0`
**Type d'application :** Action-RPG 2.5D / 3D temps réel sur navigateur web (SPA) avec wrapper desktop C#/.NET optionnel.
**Nature du document :** Extraction technique strictement factuelle de l'état actuel du code source, des assets, de la configuration et des métriques mesurées.

---

## 1. Technologies utilisées

### 1.1 Langages de programmation

| Langage | Version / Cible | Statut | Utilisation réelle dans le projet | Fichiers concernés |
| :--- | :--- | :--- | :--- | :--- |
| **TypeScript** | `~5.7.3` (`target: ES2022`, `strict: true`) | **Implémenté** | Langage principal du moteur de simulation, du moteur de rendu 3D/2.5D, du moteur audio, de l'interface utilisateur, du Web Worker et de la suite de tests unitaires/intégration. | `src/**/*.ts` (61 fichiers), `tests/**/*.test.ts` (29 fichiers), `vite.config.ts` |
| **GLSL (OpenGL Shading Language)** | WebGL 1.0 / WebGL 2.0 (GLSL ES 1.00 / 3.00 via `THREE.ShaderMaterial` et `onBeforeCompile`) | **Implémenté** | Shaders personnalisés pour l'océan (vagues de Gerstner, écume SDF, caustiques, sillage), le vent dans la végétation instanciée et les voiles, l'éclairage local à 12 lampes des sprites 2.5D et de la cape, le masquage superelliptique d'équipement, les télégraphes de combat, les sorts, le SSAO bilatéral, le tilt-shift et la distorsion thermique. | `src/render/shaders/*.ts` (8 fichiers), `src/render/sceneManager.ts`, `src/render/spriteLighting.ts`, `src/render/capePhysics.ts` |
| **HTML5 / CSS3** | Standard Living | **Implémenté** | Squelette DOM de l'interface utilisateur (HUD, minimap, inventaire, grimoire, carte du monde, bestiaire, dialogues, boutique, forge, écrans titre/pause/game over/victoire) et feuilles de style embarquées. | `index.html`, `src/ui/*.ts` |
| **JavaScript (Node.js ESM `.mjs`)** | Node ES2022 | **Implémenté** | Scripts d'outillage hors-ligne (audit des assets 3D/audio, téléchargement/génération d'assets, capture d'écran automatisée E2E). | `scripts/*.mjs` (7 fichiers), `tools/*.mjs` (3 fichiers), `tests/e2e/visual-audit.mjs` |
| **C# (.NET)** | .NET (Projets SDK) | **Implémenté (Outillage / Packaging)** | Wrapper d'exécution desktop Windows et programme d'installation situés dans le dossier `installer/`. Non exécuté dans le runtime navigateur. | `installer/runtime/Host.cs`, `installer/runtime/Host.csproj`, `installer/setup/Program.cs`, `installer/setup/Setup.csproj` |
| **Python** | Python 3 (scripts Blender / traitement d'assets) | **Implémenté (Outillage hors-ligne)** | Scripts de préparation hors-ligne des animations `.glb` et des assets du monde. Non exécuté au runtime. | `tools/bake_animations.py`, `tools/process_world_assets.py` |

### 1.2 Moteur 3D et API graphiques

| Technologie | Version | Statut | Utilisation réelle dans le projet | Fichiers concernés |
| :--- | :--- | :--- | :--- | :--- |
| **Three.js (`three`)** | `^0.174.0` (`@types/three: ^0.174.0`) | **Implémenté** | Moteur de rendu 3D principal : graphe de scène, caméra perspective, lumières, ombres `PCFSoftShadowMap`, `InstancedMesh`, `SkinnedMesh`, `AnimationMixer`, `LOD`, `PMREMGenerator` (`RoomEnvironment`), chargeurs (`GLTFLoader`, `DRACOLoader`, `KTX2Loader`, `MeshoptDecoder`), utilitaires (`SkeletonUtils`, `BufferGeometryUtils`) et post-processing (`EffectComposer`, `RenderPass`, `SSAOPass`, `UnrealBloomPass`, `ShaderPass`, `OutputPass`). | `src/render/**/*.ts`, `src/art/**/*.ts` |
| **WebGL 2.0 / WebGL 1.0** | API native navigateur | **Implémenté** | API graphique matérielle sous-jacente de `THREE.WebGLRenderer`. Détection explicite de WebGL 2 (`renderer.capabilities.isWebGL2`) et des extensions `EXT_color_buffer_float` / `EXT_color_buffer_half_float` pour le MSAA (`samples: 4`) et les cibles de rendu `HalfFloatType`, avec repli automatique sur `UnsignedByteType` sans MSAA si non supporté. | `src/render/sceneManager.ts` |
| **HTML5 Canvas 2D API** | API native navigateur | **Implémenté** | Génération procédurale de textures de secours (sprites personnages, monstres, équipements, matériaux PBR albedo/normal/roughness/AO, carte du monde), pré-rendu de la minimap, et composition de textures d'armures ajustées (`getFittedArmorTexture`). | `src/art/*.ts`, `src/render/worldRenderer.ts`, `src/render/shipRenderer.ts`, `src/ui/minimapController.ts` |
| **WebGPU** | — | **Absent** | Aucune implémentation ni import de `WebGPURenderer`. | — |

### 1.3 Bibliothèques, frameworks et moteurs spécialisés

| Catégorie | Technologie | Version | Statut | Utilisation réelle et fichiers concernés |
| :--- | :--- | :--- | :--- | :--- |
| **Framework UI** | DOM natif / TypeScript Vanilla | — | **Implémenté** | Manipulation directe du DOM sans framework externe (aucune dépendance à React, Vue, Svelte ou Angular). Fichiers : `src/ui/hudController.ts`, `src/ui/minimapController.ts`, `src/ui/modalsController.ts`, `src/ui/screensController.ts`. |
| **Moteur physique tiers** | Rapier / Cannon / Ammo / Matter | — | **Absent** | Aucun moteur physique tiers installé ni utilisé. |
| **Physique & Collisions maison** | Solveurs mathématiques TypeScript | Interne | **Implémenté** | Collisions 2D cercle-cercle, cercle-AABB et bordures harmoniques d'îles (`src/game/math.ts`, `src/game/gameEngine.ts`), physique hydro-cinématique navale à sous-pas fixes 120 Hz (`src/game/shipPhysics.ts`), champ de distance signée (SDF) côtier multi-îles et collision de coque orientée à 11 points (`src/game/shorelineNavigation.ts`), et solveur textile Verlet 3D à 143 sommets pour la cape (`src/render/capePhysics.ts`). |
| **Système audio** | Web Audio API native + `<audio>` / `fetch` | Native | **Implémenté** | Mixeur 4 bus (`master`, `music`, `sfx`, `ambience`), pool de voix polyphoniques (`28` voix par défaut, borné entre `24` et `32`), spatialisation stéréo (`StereoPannerNode`), filtres passe-bas (`BiquadFilterNode`), décodage de 237 fichiers `.ogg` locaux et synthétiseur procédural de secours (`OscillatorNode` / bruit). Fichiers : `src/audio/*.ts`. |
| **Bibliothèque d'animation tierce** | GSAP / Anime.js / Popmotion | — | **Absent** | Aucune bibliothèque d'animation externe installée. |
| **Systèmes d'animation utilisés** | `THREE.AnimationMixer` + Rigs procéduraux TypeScript | Interne + Three.js | **Implémenté** | Lecture de clips GLTF (`THREE.AnimationMixer`), rigs squelettiques procéduraux `THREE.SkinnedMesh` (Loup à 24 os, Slime hydrostatique à 9 os, Maire Mai articulé, ennemis génériques à 7 os), rig d'équipement 2D modulaire à 15 os (`solveHeroSkeletonPose`), animation UV de spritesheets 8 directions à 30 FPS et flipbooks VFX. Fichiers : `src/render/entityRenderer.ts`, `src/render/proceduralRigBuilder.ts`, `src/art/equipmentRig.ts`, `src/art/textureRegistry.ts`. |
| **Stockage local** | `window.localStorage` | Native | **Implémenté** | Sauvegarde JSON de la progression, des options graphiques et des préférences audio via une interface injectable `StorageLike`. Fichier : `src/game/saveSystem.ts`. |
| **IndexedDB / Base de données distante** | — | — | **Absent** | Aucune utilisation d'IndexedDB, SQLite, Firebase ou serveur backend. |
| **Parallélisation** | Web Workers + Transferable `ArrayBuffer` | Native | **Implémenté** | Un Web Worker ES module (`src/workers/worldSimulationWorker.ts`) géré par `WorldWorkerBridge` (`src/render/workerBridge.ts`) pour la dispersion procédurale de végétation par chunk et la cinématique de patrouilles distantes. |
| **WebAssembly (Wasm)** | `MeshoptDecoder` (Three.js JSM) | `^0.174.0` | **Implémenté** | Chargé dans `GLTFLoader` (`src/render/modelRegistry.ts`) pour le décodage matériel de géométries compressées Meshopt, et configuré dans `DRACOLoader` / `KTX2Loader` (`/assets/draco/`, `/assets/basis/`). |
| **SharedArrayBuffer / Atomics / OffscreenCanvas / Compute Shaders** | — | — | **Absent** | Non utilisés dans le projet. |

### 1.4 Outils de développement, bundler et tests

| Outil | Version (`package.json`) | Statut | Utilisation réelle | Fichiers concernés |
| :--- | :--- | :--- | :--- | :--- |
| **Vite** | `^6.2.0` | **Implémenté** | Serveur de développement (`port: 3000`), bundler de production Rollup/esbuild, et hôte du plugin personnalisé `externalModelsManifestPlugin`. | `vite.config.ts`, `package.json` |
| **Vitest** | `^3.0.8` (exécuté en `3.2.7`) | **Implémenté** | Exécuteur de tests unitaires et d'intégration en environnement Node (`29` fichiers de test, `248` tests). | `vite.config.ts`, `tests/**/*.test.ts` |
| **TypeScript Compiler (`tsc`)** | `~5.7.3` | **Implémenté** | Vérification statique des types (`npm run lint` -> `tsc --noEmit`) et pré-étape du build (`tsc && vite build`). | `tsconfig.json`, `package.json` |
| **Playwright** | Non listé dans `package.json` | **Partiellement implémenté (Script hors-ligne)** | Importé uniquement dans le script d'audit visuel `tests/e2e/visual-audit.mjs` (`import { chromium } from 'playwright'`). Non installé dans `package.json` et non exécuté par `vitest`. | `tests/e2e/visual-audit.mjs` |

### 1.5 Distinction entre dépendances installées et technologies réellement utilisées

- **Dépendances de production (`dependencies` dans `package.json`) :**
  - `three` (`^0.174.0`) : **100 % utilisé** en production dans `src/render/**` et `src/art/**`.
- **Dépendances de développement (`devDependencies` dans `package.json`) :**
  - `@types/three` (`^0.174.0`), `typescript` (`~5.7.3`), `vite` (`^6.2.0`), `vitest` (`^3.0.8`) : **100 % utilisés** pour le typage, le build et les tests.
  - Aucune dépendance superflue ou inutilisée n'est présente dans `package.json`.

---

## 2. Architecture du projet

### 2.1 Arborescence complète des dossiers et fichiers pertinents

```text
/
├── index.html                                  # Point d'entrée HTML, structure DOM UI et styles CSS
├── package.json                                # Manifeste NPM, scripts et dépendances
├── tsconfig.json                               # Configuration du compilateur TypeScript
├── vite.config.ts                              # Configuration Vite, Vitest et plugin external-manifest
├── metadata.json                               # Métadonnées de l'application
├── README.md                                   # Documentation générale du projet
├── ASSET_INTEGRATION_MANIFEST.md               # Manifeste d'intégration des assets
├── ASSET_PRODUCTION_MATRIX.md                  # Matrice de production des assets
├── GRAPHIFY_ASSET_AUDIT.md                     # Rapport d'audit des assets
├── MARITIME_OVERHAUL_REPORT.md                 # Documentation technique du système maritime
├── CREDITS.md                                  # Crédits artistiques et licences
├── installer/                                  # Wrapper desktop Windows (.NET / C#)
│   ├── runtime/ (Host.cs, Host.csproj)
│   └── setup/ (Program.cs, Setup.csproj)
├── scripts/                                    # Scripts Node.js (.mjs) de maintenance et d'audit d'assets
├── tools/                                      # Scripts Python/Node de préparation de modèles et animations
├── public/
│   └── assets/                                 # 495 fichiers d'assets statiques servis à l'exécution
│       ├── animations_manifest.json            # Manifeste des animations
│       ├── audio/                              # 237 fichiers .ogg (8 musiques + 229 SFX répartis en 9 sous-dossiers)
│       ├── models/                             # 96 modèles 3D .glb (buildings, characters, dungeons, external, nature, props, weapons)
│       ├── sprites/                            # 123 textures .png (characters, equipment, items, monsters, props, ui, vfx)
│       └── textures/                           # 13 .png + 18 .webp (surfaces PBR et terrains)
├── src/
│   ├── main.ts                                 # Point d'entrée applicatif, préchargement, boucle requestAnimationFrame et routage d'événements
│   ├── game/                                   # Couche de simulation pure (0 dépendance à Three.js ou au DOM)
│   │   ├── types.ts                            # Interfaces et types centraux de l'état du jeu
│   │   ├── math.ts                             # Primitives géométriques 2D, collisions cercle/AABB, PRNG mulberry32, profils d'îles
│   │   ├── gameEngine.ts                       # Moteur d'état principal, déplacements, interactions, zones, bateau, compagnon
│   │   ├── combat.ts                           # Calculs de dégâts, combos, esquives, lancement des 7 sorts, butin
│   │   ├── enemyAI.ts                          # Machine à états finis des ennemis/boss, télégraphes, projectiles, zones de danger, pièges
│   │   ├── progression.ts                      # Courbes d'XP, niveaux, statistiques d'équipement et amélioration à la forge
│   │   ├── quests.ts                           # Machine à états de la campagne principale et des quêtes secondaires
│   │   ├── saveSystem.ts                       # Sérialisation, validation, migration et persistance localStorage
│   │   ├── shipPhysics.ts                      # Solveur hydro-cinématique naval à pas fixe 1/120 s
│   │   ├── shorelineNavigation.ts              # Champ de distance signée (SDF) côtier multi-îles et collision de coque à 11 points
│   │   ├── spatialHash.ts                      # Grille de hachage spatial 2D générique (SpatialHashGrid<T>)
│   │   ├── statusEffects.ts                    # Gestion des altérations d'état (burn, freeze, shock, poison, slow, aegis, stagger)
│   │   ├── heroDirection.ts                    # Hystérésis octogonale 8 directions et machine d'états d'animation du héros
│   │   └── input.ts                            # Capture clavier/souris/tactile, buffer d'actions et raycasting plan monde
│   ├── data/                                   # Données statiques déclaratives
│   │   ├── worldData.ts                        # Configuration de l'overworld (PNJ, camps d'ennemis, coffres, portails, décor)
│   │   ├── worldIslands.ts                     # Définitions géométriques et thématiques des 8 îles de l'archipel
│   │   ├── dungeonsData.ts                     # Topologie des 6 donjons (salles, murs AABB, piliers, torches, pièges, boss)
│   │   ├── enemiesData.ts                      # Archétypes des 18 ennemis (12 réguliers + 6 boss) et patterns d'attaque
│   │   ├── equipmentData.ts                    # Catalogue des 27 pièces d'équipement (armes, armures, casques)
│   │   ├── spellsData.ts                       # Catalogue des 7 sorts et coûts/scaling par niveau
│   │   ├── questsData.ts                       # Graphe des quêtes, étapes et dialogues FR
│   │   └── bestiaryData.ts                     # Entrées narratives et statistiques du bestiaire
│   ├── art/                                    # Pipeline de textures procédurales Canvas2D et chargement HD asynchrone
│   │   ├── palette.ts                          # Palette chromatique et utilitaires Canvas 2D
│   │   ├── hdAssets.ts                         # Table de correspondance clé logique -> chemin PNG HD et dimensions
│   │   ├── textureRegistry.ts                  # Registre central de textures, découpage UV de spritesheets, PBR et cache
│   │   ├── equipmentRig.ts                     # Squelette 2D à 15 os du héros et calibration des 27 équipements
│   │   ├── vfxManifest.ts                      # Manifeste des 16 feuilles flipbooks VFX
│   │   ├── mapTexture.ts                       # Génération Canvas2D de la carte parchemin de l'archipel
│   │   ├── spriteHero.ts                       # Génération procédurale de secours des planches du héros
│   │   ├── spriteEntities.ts                   # Génération procédurale de secours des monstres, boss et PNJ
│   │   └── spriteProps.ts                      # Génération procédurale de secours des arbres, bâtiments et accessoires
│   ├── render/                                 # Couche de rendu 3D / 2.5D Three.js
│   │   ├── sceneManager.ts                     # WebGLRenderer, caméra diorama, lumières, ombres, post-processing, warm-up GPU
│   │   ├── worldRenderer.ts                    # Rendu de l'archipel, streaming par chunks, océan shader, donjons 3D, portails
│   │   ├── entityRenderer.ts                   # Rendu du héros (rig 2.5D + cape 3D), PNJ, compagnons, ennemis 3D et rigs procéduraux
│   │   ├── effectsRenderer.ts                  # Pools de particules, télégraphes shader, sorts 3D, flipbooks, décalcomanies, pas
│   │   ├── shipRenderer.ts                     # Navire 3D assemblé, voiles animées par shader, sillage ruban, écume et embruns
│   │   ├── modelRegistry.ts                    # Catalogue des 52 modèles .glb + manifeste externe, instanciation, auto-LOD et fallbacks
│   │   ├── proceduralRigBuilder.ts             # Construction de SkinnedMesh procéduraux (Loup 24 os, Slime 9 os, Mai, ennemis 7 os)
│   │   ├── capePhysics.ts                      # Simulation textile Verlet 11×13 et shader PBR tissé de la cape
│   │   ├── spriteLighting.ts                   # Injection shader onBeforeCompile d'éclairage local à 12 lampes et masques héros
│   │   ├── weatherSystem.ts                    # Contrôleur météo déterministe (clair, brume, pluie, tempête), éclairs et VFX pluie/brume
│   │   ├── wildlifeSystem.ts                   # Simulation instanciée de la faune (oiseaux, papillons, lucioles, petits animaux, dauphins)
│   │   ├── floatingText.ts                     # Pool DOM de textes flottants de dégâts/soins projetés depuis l'espace 3D
│   │   ├── workerBridge.ts                     # Pont asynchrone vers le Web Worker avec fallback synchrone
│   │   └── shaders/                            # Modules de shaders GLSL (water, ship, prop, spell, slash, telegraph, tiltShift, heatDistortion)
│   ├── audio/                                  # Moteur audio hybride Web Audio API + fichiers .ogg locaux
│   │   ├── audioEngine.ts                      # Façade publique du système audio et mixeur 4 bus
│   │   ├── audioManifest.ts                    # Catalogue des 107 groupes de SFX et paramètres de variation
│   │   ├── audioVoicePool.ts                   # Pool de voix polyphoniques avec éviction par priorité
│   │   ├── localMusic.ts                       # Lecteur de pistes musicales .ogg avec crossfade
│   │   ├── sfxSynth.ts                         # Synthétiseur procédural Web Audio de secours
│   │   ├── spatialAmbience.ts                  # Émetteurs d'ambiance spatialisés 2D/3D (vagues, mouettes, torches, forge, cristaux)
│   │   └── weatherAudio.ts                     # Synthèse continue de vent, pluie, houle et tonnerre
│   ├── ui/                                     # Contrôleurs d'interface DOM
│   │   ├── hudController.ts                    # Barres de vie/mana/XP, sorts, boussole, bannière de boss, dialogue, tutoriel
│   │   ├── minimapController.ts                # Minimap circulaire Canvas 2D temps réel
│   │   ├── modalsController.ts                 # Fenêtres modales (inventaire, grimoire, carte, quêtes, bestiaire, boutique, forge)
│   │   └── screensController.ts                # Écrans plein écran (titre, options, pause, game over, victoire, transition de zone)
│   └── workers/
│       └── worldSimulationWorker.ts            # Web Worker de calcul de dispersion de végétation et de patrouilles distantes
└── tests/                                      # 29 suites de tests Vitest + 1 script E2E visuel
```

### 2.2 Organisation des modules et séparation des responsabilités

L'architecture est structurée en **6 couches unidirectionnelles** :

1. **Couche Données (`src/data/`)** : Contient uniquement des structures de données immuables (définitions des îles, donjons, ennemis, équipements, sorts, quêtes, bestiaire). Ne dépend d'aucune couche d'exécution.
2. **Couche Simulation (`src/game/`)** : Contient toute la logique métier, les mathématiques, la physique terrestre et navale, l'IA, le combat, la progression et la sauvegarde.
   - **Invariant architectural vérifié par test (`tests/overhaul3dAndCampaign.test.ts`)** : Aucun fichier de `src/game/` n'importe `three` ni n'accède à `window`/`document` (à l'exception de l'accès encapsulé à `window.localStorage` dans `saveSystem.ts` et des écouteurs clavier/souris dans `input.ts`).
   - La simulation communique avec l'extérieur exclusivement via son arbre d'état `engine.state` (`GameState`) et une file d'événements typés `GameEvent[]` consommée à chaque frame par `engine.consumeEvents()`.
3. **Couche Art & Textures (`src/art/`)** : Fournit les textures `THREE.CanvasTexture` et `THREE.Texture` au moteur de rendu, le découpage UV des spritesheets 8 directions et la cinématique inverse/directe 2D de l'équipement du héros (`equipmentRig.ts`).
4. **Couche Rendu 3D/2.5D (`src/render/` et `src/workers/`)** : Lit `engine.state` en lecture seule et consomme les `GameEvent[]` pour mettre à jour la scène Three.js. Ne modifie jamais l'état de simulation du jeu.
5. **Couche Audio (`src/audio/`)** : Lit l'état courant (zone, navigation, météo, position des émetteurs) et réagit aux événements de combat/interaction pour piloter les 4 bus Web Audio.
6. **Couche Interface Utilisateur (`src/ui/`)** : Lit `engine.state` avec détection de changement (dirty-checking) pour mettre à jour le DOM et renvoie les actions utilisateur vers `GameEngine` et `AudioEngine` via des callbacks injectés dans `src/main.ts`.

### 2.3 Points d'entrée et cycle de vie du jeu

- **Point d'entrée HTML :** `/index.html` charge `/src/main.ts` via `<script type="module" src="/src/main.ts"></script>`.
- **Point d'entrée TypeScript :** `bootstrap()` dans `/src/main.ts` (exécuté immédiatement à la fin du module).
- **Cycle de vie complet :**
  1. **Initialisation synchrone (< 1 frame)** :
     - Instanciation de `AudioEngine`, `TextureRegistry` (génère immédiatement les textures procédurales de secours), `ModelRegistry`, `GameEngine`, `WeatherController`, `InputManager`.
     - Lecture des options sauvegardées (`loadGameOptions`, `loadAudioPreferences`).
     - Instanciation de `SceneManager`, application du preset de qualité graphique (`high`, `medium` ou `performance`), création de `WorldRenderer`, `ShipRenderer`, `WildlifeSystem`, `EntityRenderer`, `EffectsRenderer`, `WeatherVfxRenderer`, `FloatingTextManager` et des 4 contrôleurs UI (`HudController`, `MinimapController`, `ModalsController`, `ScreensController`).
     - Exposition de l'API d'inspection `window.__CAT_QUEST__`.
  2. **Préchargement asynchrone étagé (non bloquant pour l'écran titre)** :
     - **Stage 0 (parallèle au démarrage)** : `textureRegistry.loadAllHdAssets()` (charge les PNG HD actifs), `modelRegistry.loadExternalManifest()`, `modelRegistry.preloadModels(OVERWORLD_STAGE1_MODELS, { batchSize: 4, yieldMs: 10 })` (modèles critiques du village et de la côte), et `audioEngine.preloadEssentialSfx()`.
     - **Warm-up GPU** : Envoi des textures chargées dans la file `sceneManager.enqueueTextureWarmup(...)` et pré-compilation asynchrone des shaders `sceneManager.compileShadersAsync()`.
     - **Stage 2 (différé de `2500 ms` après le Stage 1)** : `modelRegistry.preloadModels(OVERWORLD_STAGE2_MODELS, { batchSize: 1, yieldMs: 90 })` charge les modèles des îles éloignées en arrière-plan pendant que le joueur est sur l'écran titre ou au village.
  3. **Chargement de zone initial** : `worldRenderer.loadZone('overworld', engine.state)`.
  4. **Boucle principale (`requestAnimationFrame(tick)`)** : S'exécute en continu tant que la page est ouverte.
  5. **Destruction (`pagehide`)** : L'écouteur `window.addEventListener('pagehide', cleanup, { once: true })` annule la `requestAnimationFrame`, détruit tous les contrôleurs UI, appelle `.dispose()` sur chaque sous-système de rendu/audio/registres et ferme le Web Worker.

### 2.4 Organisation exacte de la boucle principale (`tick` dans `src/main.ts`)

À chaque frame `requestAnimationFrame(now)` :
1. **Calcul du delta time (`rawDt`)** : `Math.min(0.05, Math.max(0.001, (now - lastTime) / 1000))` et mise à jour de `smoothedFps` par moyenne mobile exponentielle (`0.9 * smoothedFps + 0.1 * instantFps`).
2. **Lecture des entrées** : `inputManager.poll((ndcX, ndcY) => sceneManager.ndcToWorld(ndcX, ndcY))`.
3. **Pas de simulation** : `engine.step(rawDt, inputSnapshot)` (si aucun modal bloquant n'est ouvert).
4. **Traitement des événements (`processGameEvents`)** : Consomme `engine.consumeEvents()` et déclenche les SFX, secousses caméra (`sceneManager.addShake`), textes flottants (`floatingTextManager.spawn`), effets visuels (`effectsRenderer.handleEvents`, `worldRenderer.handleEvents`), transitions d'écran et sauvegardes automatiques.
5. **Détection de changement de zone** : Si `state.currentZone !== loadedZone`, met à jour l'éclairage (`sceneManager.setZoneLighting`), charge la géométrie de la nouvelle zone (`worldRenderer.loadZone`), déclenche le chargement à la demande des modèles du donjon (`ensureDungeonAssetsLoaded`) et recale la caméra (`sceneManager.snapCameraTo`).
6. **Mise à jour météo et atmosphère** : `weatherController.update(rawDt, ...)` puis `syncAtmosphereAndAudio(rawDt, weatherSnapshot)` (synchronise brouillard, exposition, lumières locales, audio météo et émetteurs spatiaux).
7. **Synchronisation du thème musical** : `audioEngine.setMusicTheme(engine.getRecommendedMusicTheme())`.
8. **Mise à jour des systèmes 3D** :
   - `worldRenderer.update(state, rawDt, sceneManager.cameraLookAt.x, sceneManager.cameraLookAt.z)`
   - `shipRenderer.update(state, rawDt, sceneManager.elapsedTime)`
   - `wildlifeSystem.update(rawDt, sceneManager.elapsedTime, ...)`
   - `entityRenderer.update(state, rawDt, sceneManager.elapsedTime, ...)`
   - `effectsRenderer.update(state, rawDt, sceneManager.elapsedTime)`
   - `sceneManager.updateCamera(focusX, focusZ, rawDt, cameraZoomTarget)`
   - `weatherVfx.update(rawDt, sceneManager.elapsedTime, focusX, focusZ, weatherSnapshot)`
9. **Rendu WebGL / Post-Processing** : `sceneManager.render(rawDt)` (inclut `stepTextureWarmup(2.2, 4)` et `composer.render(dt)`).
10. **Mise à jour de l'interface DOM** : `floatingTextManager.update(rawDt)`, `hudController.update(state)`, `minimapController.update(state, rawDt)`, `modalsController.update(state)`, `screensController.update(state)`.

---

## 3. Moteur 3D et rendu graphique

### 3.1 Configuration du renderer (`src/render/sceneManager.ts`)

- **Instance :** `new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' })`.
- **Espace colorimétrique et Tone Mapping :**
  - `renderer.outputColorSpace = THREE.SRGBColorSpace`
  - `renderer.toneMapping = THREE.ACESFilmicToneMapping`
  - `renderer.toneMappingExposure = 1.05` (modulé dynamiquement à chaque frame vers `1.05 - stormDarkness * 0.32` avec un plancher à `0.72`).
- **Ratio de pixels (`setPixelRatio`) :**
  - Détecte les rastériseurs logiciels (`SwiftShader`, `llvmpipe`, `software rasterizer`, `basic render driver`, `warp`) via `WEBGL_debug_renderer_info`.
  - Plafonné à `0.5` sur rastériseur logiciel ; sur GPU matériel, plafonné selon le preset de qualité : `1.5` (`high`), `1.25` (`medium`), `1.0` (`performance`), avec une borne maximale absolue à `2.0`.

### 3.2 Gestion des scènes et éclairage global (IBL)

- **Scène unique :** Une seule instance `THREE.Scene` (`sceneManager.scene`) persiste durant toute la session.
- **Brouillard :** `THREE.FogExp2(0x9bd9ff, 0.0065)` ajusté dynamiquement selon la zone (overworld vs les 6 thèmes de donjon), le cycle jour/nuit et la météo.
- **Image-Based Lighting (IBL) :** Généré au démarrage via `THREE.PMREMGenerator` à partir de `new RoomEnvironment()` (`sigma = 0.04`), assigné à `scene.environment` avec `scene.environmentIntensity = 0.55` (modulé entre `0.58` le jour, `0.26` en donjon et `0.06` par nuit d'orage).

### 3.3 Caméras

- **Caméra unique :** `THREE.PerspectiveCamera(fov, aspect, 0.5, 300)` (plan proche `0.5`, plan lointain `300`).
- **FOV adaptatif (`computeResponsiveFov`) :** FOV vertical de base `38°` pour un style diorama isométrique ; si le ratio largeur/hauteur passe sous `1.2` (écrans étroits/mobiles), le FOV augmente jusqu'à `62°` (`38 * (1.15 / max(0.45, aspect))`).
- **Cinématique de suivi diorama :**
  - Sur l'écran titre (`phase === 'title'`), la caméra décrit une orbite panoramique autour du centre de Félingard (`rayon X = 11.5`, `rayon Z = 8.5`, `hauteur Y = 23.5`).
  - En jeu, la caméra suit la cible `(targetX, targetZ)` avec un offset de `(0, 19 * zoom, 17.5 * zoom)`, un `lookAt` sur `(targetX, 0.5, targetZ - 0.8)` et un amortissement exponentiel `1 - exp(-7.5 * dt)`.
  - **Zoom dynamique :** `0.85` (village / dialogue PNJ), `1.0` (exploration standard), `1.15` (arène du boss Drak-Miaou), `1.22` à `1.36` (navigation maritime selon la vitesse du navire).
  - **Camera Shake :** Amortissement linéaire (`shakeDuration`, `shakeIntensity`) combinant deux sinusoïdes haute fréquence (`37 Hz` et `43 Hz`) sur X et Z.

### 3.4 Lumières et ombres

- **Éclairage analytique global :**
  1. `THREE.AmbientLight(0xfff4e0, 0.28)`
  2. `THREE.HemisphereLight(0xb4e2ff, 0x637a3f, 0.32)`
  3. `THREE.DirectionalLight(0xffe5ba, 1.55)` (soleil / lune / lumière directionnelle de donjon).
- **Pool de lumières ponctuelles dynamiques (`torchPool`) :**
  - `MAX_ACTIVE_TORCH_LIGHTS = 8` instances pré-allouées de `THREE.PointLight` (`decay = 2`, `castShadow = false`).
  - Sélectionne à chaque frame les 8 sources les plus proches du centre caméra parmi toutes les torches/lampadaires de la zone par tri par insertion en place sur des tableaux typés (`Int32Array(8)`, `Float32Array(8)`), sans allocation mémoire ni appel à `Math.sqrt`.
  - Scintillement organique multi-harmonique (`sin(t * 7.5) + sin(t * 13.3) + cos(t * 19.7)`).
- **Éclairage shader local à 12 lampes (`SPRITE_LIGHT_UNIFORMS` dans `src/render/spriteLighting.ts`) :**
  - `SPRITE_LIGHT_COUNT = 12` slots `THREE.Vector4` (`posRange` + `colorIntensity`) partagés entre tous les matériaux de sprites 2.5D et la cape 3D :
    - Slots `0..7` : les 8 torches/lampadaires du monde actifs.
    - Slot `8` : lanterne personnelle du héros (activée la nuit, sous la pluie ou en donjon).
    - Slot `9` : lueur élémentaire de l'arme équipée du héros.
    - Slot `10` : aura lumineuse du compagnon `Miaou-sprit`.
    - Slot `11` : lueur dynamique du boss, de l'ennemi élite ou du sort actif le plus proche.
- **Ombres portées (`Shadow Map`) :**
  - Type : `THREE.PCFSoftShadowMap`.
  - Résolution : `2048 × 2048` sur `dirLight.shadow.mapSize`.
  - Frustum orthographique directionnel : `±28` unités en gameplay (`±52` sur l'écran titre), `near = 0.5`, `far = 95`, `bias = -0.0005`, `normalBias = 0.02`.
  - **Stabilisation sub-texel (Anti-Shadow Swimming) :** La cible de la lumière directionnelle est accrochée à une grille de taille `worldUnitsPerTexel = (shadowExtent * 2) / 2048`.
  - **Filtrage des lanceurs d'ombres :** Les petits accessoires végétaux (`nature_bush`, `nature_grass_*`, `nature_flower_*`, `nature_mushroom_*`, `prop_cheese_*`) ont `castShadow = false` ; leurs ombres au sol sont remplacées par un unique `THREE.InstancedMesh` de disques d'ombre de contact (`ZoneStaticShadows`).
  - Les ombres sont désactivées en preset `performance` ou sur rastériseur logiciel.

### 3.5 Matériaux, géométries et shaders personnalisés

- **Matériaux utilisés :**
  - `THREE.MeshStandardMaterial` : Utilisé pour tous les terrains PBR, bâtiments, arbres, rochers, murs de donjons, navire, équipements 3D, ennemis 3D, sprites 2.5D éclairés (`createLitSpriteMaterial`) et cape (`createCapeClothMaterial`).
  - `THREE.MeshBasicMaterial` : Utilisé pour les disques d'ombres de contact, les particules simples, les anneaux d'impact, les empreintes de pas et les décalcomanies au sol.
  - `THREE.ShaderMaterial` : Utilisé pour l'océan, le sillage naval, les télégraphes de combat, les arcs de coupe d'arme, les 12 effets de sorts, les sceaux/vortex de portails et les passes de post-processing.
- **Inventaire complet des shaders personnalisés :**

| Fichier | Shaders / Fonctions | Rôle technique |
| :--- | :--- | :--- |
| `src/render/shaders/waterShader.ts` | `createWaterShaderMaterial`, `updateWaterUniforms` | Océan 2.5D : déplacement vertical/horizontal par 3 trains d'ondes de Gerstner, palette bathymétrique à 3 profondeurs, écume côtière analytique calculée contre 8 îles (`uIslandCoasts[8]`), caustiques dual-layer, spéculaire solaire Blinn-Phong et sillage en V de Kelvin derrière le navire. Inclut des gardes de sortie rapide (`coastDist < 28.0`, `wakeX > -1.0 && wakeX < 28.0`). |
| `src/render/shaders/shipShaders.ts` | `applySailWindShader`, `createShipWakeMaterial`, `createShipBowFoamMaterial`, `createHullWaterRippleMaterial`, `createWindStreakMaterial` | Déformation vertex des voiles par le vent et la vitesse, ruban de sillage écumeux animé, vague d'étrave, ondulations de flottaison à l'arrêt et filets de vent aériens. |
| `src/render/shaders/propShaders.ts` | `applyVegetationWindShader`, `applyInstancedVegetationWindShader`, `createPortalRunicSealMaterial`, `createPortalExitVortexMaterial`, `createWeaponSlashArcMaterial` | Balancement des arbres/herbes au vent (compatible `USE_INSTANCING`) + pliage radial au passage du héros (`SHARED_HERO_BEND_UNIFORMS`), sceau runique rotatif des portails, vortex de sortie de donjon et arc de coupe de mêlée. |
| `src/render/shaders/spellShaders.ts` | 12 constructeurs `create*Material` (`FlameRing`, `HeatHaze`, `LightningBeam`, `LightningScorch`, `IceCrystal`, `FrostMist`, `HealBeam`, `HealRing`, `AegisDome`, `PounceRibbon`, `MeteorBlast`, `QuestArrow`) | Shaders procéduraux dédiés aux 7 sorts du jeu (anneau de feu FBM, réfraction thermique, arc électrique, brûlure au sol, cristal de glace facetté, brume givrée, colonne de soin, dôme hexagonal Aegis, ruban de bond, cratère de météore) et flèche directionnelle de quête. |
| `src/render/shaders/slashShader.ts` | `createSlashShaderMaterial`, `createProjectileTrailMaterial`, `createFlipbookVfxMaterial` | Traînées d'armes, traînées de projectiles ennemis et découpage UV dynamique de grilles flipbooks VFX (`uCols`, `uRows`, `uFrame`) avec teinte et alpha. |
| `src/render/shaders/telegraphShader.ts` | `createTelegraphShaderMaterial` | Rendu SDF/polaire anti-aliasé au sol des zones d'attaque ennemies (`circle`, `cone`, `line`, `ring`) avec front de remplissage progressif et pulsation d'alerte. |
| `src/render/spriteLighting.ts` | `createLitSpriteMaterial`, `updateHeroSpriteMaskUniforms` | Hook `onBeforeCompile` sur `MeshStandardMaterial` : injecte la boucle d'éclairage des 12 lampes locales (Lambert enveloppé + spéculaire Blinn-Phong + rim light) et le masquage superelliptique UV (`uHeroTorsoMask`, `uHeroHeadMask`) pour masquer la tête/torse 2D sous les casques/armures. |
| `src/render/capePhysics.ts` | `createCapeClothMaterial` | Hook `onBeforeCompile` sur `MeshStandardMaterial` : génère un micro-relief de tissage textile procédural (`uWeaveType`: twill, brocart, écailles, soie, fourrure), sheen anisotrope de velours, broderies d'ourlet métalliques/émissives et éclairage local à 12 lampes. |
| `src/render/shaders/tiltShiftShader.ts` | `createTiltShiftVignettePass` | Passe post-process combinant flou de profondeur de champ miniature (5 taps en haut et bas de l'écran), vignettage doux et légère saturation (`1.04`). |
| `src/render/shaders/heatDistortionShader.ts` | `createHeatDistortionPass`, `createHeatDistortionMeshMaterial` | Passe plein écran et matériau local de réfraction UV par carte de normales animée (activée lors des rugissements/chocs de Drak-Miaou et des sorts de feu). |
| `src/render/sceneManager.ts` | `DioramaBilateralBlurShader` (`DioramaSSAOPass`) | Flou bilatéral séparable 2 passes (horizontal + vertical, 9 taps) guidé par la profondeur linéarisée et les normales view-space pour le SSAO demi-résolution. |

### 3.6 Post-processing (`src/render/sceneManager.ts`)

Le pipeline `EffectComposer` utilise un `THREE.WebGLRenderTarget` en `THREE.HalfFloatType` avec MSAA `samples: 4` (si WebGL 2 + `EXT_color_buffer_float`). Les passes sont chaînées dans l'ordre suivant :
1. **`RenderPass(scene, camera)`** : Rendu principal de la scène.
2. **`DioramaSSAOPass` (sous-classe personnalisée de `SSAOPass`)** :
   - Exécutée à **demi-résolution (`resolutionScale = 0.5`)** avec un noyau de **16 échantillons (`kernelSize = 16`)**, `kernelRadius = 4.2`, `minDistance = 0.002`, `maxDistance = 0.11`.
   - Exclut automatiquement de la passe de normales/profondeur tous les objets transparents, `alphaTest > 0`, `THREE.Sprite`, `THREE.Points`, `THREE.Line` ou marqués `userData.skipSSAO = true` via un parcours itératif par pile pré-allouée (`collectSSAOExcludedVisibility`).
   - Applique un flou bilatéral séparable H+V guidé par profondeur et normales.
   - Actif uniquement en preset `high` (`ssaoPass.enabled = qualityPreset === 'high' && !isSoftwareGl`).
3. **`UnrealBloomPass`** : `strength = 0.34`, `radius = 0.38`, `threshold = 0.90`. Actif en presets `high` et `medium`.
4. **`tiltShiftPass` (`ShaderPass`)** : Focus vertical à `0.50`, zone nette `0.38`, flou max `2.0 px` en `high` (`1.4 px` en `medium`). Actif en presets `high` et `medium`.
5. **`heatDistortionPass` (`ShaderPass`)** : Désactivé par défaut (`enabled = false`), activé dynamiquement uniquement lorsque `uIntensity > 0.005` (boss Drak-Miaou ou explosion thermique).
6. **`OutputPass`** : Application finale du tone mapping ACES Filmic et conversion sRGB.

En preset `performance` ou sur rastériseur logiciel (`isSoftwareGl`), `EffectComposer` est contourné au profit d'un appel direct à `this.renderer.render(this.scene, this.camera)`.

### 3.7 Particules et transparence

- **Particules :** Gérées sans `THREE.Points` via des pools de `THREE.Mesh` (`SphereGeometry`, `RingGeometry`, `PlaneGeometry`, `CircleGeometry`) dans `src/render/effectsRenderer.ts` et des `THREE.InstancedMesh` dans `src/render/weatherSystem.ts` (`520` gouttes de pluie + `84` nappes de brume marine) et `src/render/worldRenderer.ts` (pétales portés par le vent, flammes de torches et feux de camp).
- **Transparence :**
  - Les sprites 2.5D de personnages et d'équipements utilisent `alphaTest: 0.08` ou `0.06` avec `transparent: true` et un tri de profondeur explicite par couches `renderOrder` (`2` à `8`) et décalage Z (`zOffset` de `-0.036` à `+0.056`) dans `src/render/entityRenderer.ts`.
  - Les modèles 3D `.glb` du monde ont `transparent = false` et `depthWrite = true` forcés sur leurs matériaux opaques (`ModelRegistry.instantiate`) pour éviter les erreurs de tri de transparence.

### 3.8 Draw calls, Instancing, Batching, Culling et LOD

| Mécanisme | Statut | Implémentation exacte et fichiers concernés |
| :--- | :--- | :--- |
| **GPU Instancing (`THREE.InstancedMesh`)** | **Implémenté** | Utilisé massivement dans : <br>• `src/render/worldRenderer.ts` : tous les arbres, rochers, buissons, herbes, fleurs et champignons de l'overworld sont regroupés par sous-maillage (`OverworldPool_<modelKey>_p*`), ainsi que les lampadaires (3 `InstancedMesh` : socles, lanternes, ampoules), panneaux indicateurs, clôtures, arches de portails, flammes de feux de camp, flammes de torches de donjons, colliers de piliers de donjons, ombres de contact statiques (`ZoneStaticShadows`) et pétales de vent.<br>• `src/render/wildlifeSystem.ts` : 5 `InstancedMesh` couvrant toute la faune (36 oiseaux, 28 papillons, 32 lucioles, 22 petits animaux terrestres, 8 dauphins).<br>• `src/render/weatherSystem.ts` : 2 `InstancedMesh` pour la météo (520 gouttes de pluie + 84 brumes d'embruns). |
| **Static Geometry Merging (Batching)** | **Implémenté** | Utilise `mergeGeometries` (`three/examples/jsm/utils/BufferGeometryUtils.js`) via `mergeStaticGeometries()` : <br>• `src/render/worldRenderer.ts` : fusionne tous les murs d'un donjon en 2 draw calls (`DungeonWallsSides` et `DungeonWallsTops`), ainsi que les prototypes procéduraux de panneaux, clôtures, lampadaires et balise du tableau de quêtes.<br>• `src/render/shipRenderer.ts` : fusionne les 29 primitives géométriques de la coque, du pont, des canons et du gréement du navire par matériau partagé (`mergeGroupByMaterial`). |
| **Gel des matrices statiques (`matrixAutoUpdate = false`)** | **Implémenté** | `freezeStaticTree()` dans `src/render/worldRenderer.ts` parcourt tous les arbres d'objets statiques après placement, appelle `updateMatrixWorld(true)` et désactive `matrixAutoUpdate = false` pour éliminer le recalcul CPU des matrices à chaque frame. |
| **Frustum Culling & Chunk Culling** | **Implémenté** | • `frustumCulled = true` sur les maillages individuels et les groupes de chunks (`frustumCulled = false` uniquement sur les `InstancedMesh` globaux dont les instances couvrent tout l'archipel).<br>• En plus du frustum culling de Three.js, `WorldRenderer.update()` désactive (`visible = false`) tous les chunks situés hors de la grille `7 × 7` (`ACTIVE_CHUNK_RADIUS = 3`, taille de chunk `44 u`) autour de la caméra via `SpatialHashGrid.queryRadius()`. |
| **LOD (Level of Detail)** | **Implémenté** | Deux niveaux de LOD complémentaires :<br>1. **LOD par chunk (`resolveLodTier` dans `src/render/worldRenderer.ts`)** : 4 paliers de distance au joueur (`high <= 42 u`, `medium <= 86 u`, `low <= 155 u`, `culled > 155 u`). Les groupes de micro-détails (`detailGroup` : fleurs, buissons, petits accessoires) sont masqués dès le palier `low`.<br>2. **Auto-LOD géométrique (`THREE.LOD` dans `src/render/modelRegistry.ts`)** : Pour tout modèle `.glb` dépassant `40 000` triangles (`HIGH_POLY_LOD_TRIANGLE_THRESHOLD = 40_000`) instancié avec `enableLod: true`, un niveau de détail simplifié (`createSimplifiedLodProxy`) est automatiquement attaché à la distance `LOD_PROXY_DISTANCE = 58 u`. |
| **Occlusion Culling** | **Absent** | Aucune requête d'occlusion matérielle WebGL (`WebGLQuery` / `ANY_SAMPLES_PASSED`) ni Hi-Z buffer n'est implémentée. |

---

## 4. Gestion des performances

### 4.1 Gestion de la Game Loop, du temps et des FPS

- **Boucle unique :** `window.requestAnimationFrame(tick)` dans `src/main.ts`.
- **Clamping du delta time :** `rawDt` est borné entre `0.001 s` (`1 ms`) et `MAX_DELTA_SEC = 0.05 s` (`50 ms`, soit 20 FPS minimum) pour empêcher l'explosion des intégrateurs physiques lors d'un changement d'onglet.
- **Sous-échantillonnage physique :**
  - Le solveur naval (`stepShipPhysics` dans `src/game/shipPhysics.ts`) découpe `rawDt` en sous-pas fixes de `1 / 120 s` (`8.33 ms`) avec subdivision dynamique supplémentaire si le déplacement par sous-pas dépasse `0.30 u`.
  - Le solveur textile Verlet de la cape (`CapeClothSolver.update` dans `src/render/capePhysics.ts`) borne son pas d'intégration interne à `0.022 s` (`22 ms`) avec 5 itérations de relaxation des contraintes par frame.
- **Cadencement sur rastériseur logiciel :** Si `sceneManager.isSoftwareGl` est détecté (ex. SwiftShader en environnement headless CI), `scheduleNextTick()` utilise `window.setTimeout(..., 180)` au lieu de `requestAnimationFrame` pour éviter la saturation CPU.
- **Mesure des FPS :** Moyenne mobile exponentielle `smoothedFps = smoothedFps * 0.9 + (1 / rawDt) * 0.1` exposée via `window.__CAT_QUEST__.getMetrics()`.

### 4.2 Optimisations CPU et GPU

- **Étalement temporel de la construction des chunks (`WorldRenderer`) :**
  - Au chargement de l'overworld, seuls les chunks situés dans un rayon immédiat de `44 * 2.15 = 94.6 u` (`IMMEDIATE_CHUNK_BUILD_RADIUS_SQ`) autour du héros sont construits de manière synchrone.
  - Les chunks des îles distantes sont placés dans `pendingChunkBuildQueue` et construits progressivement dans `worldRenderer.update()` avec un budget strict de **`4.5 ms` par frame** (`PROGRESSIVE_CHUNK_BUDGET_MS = 4.5`).
  - Lorsqu'un modèle `.glb` Stage 2 termine son chargement en arrière-plan, le remplacement de son fallback procédural est également étalé dans `pendingModelUpgradeQueue` sous ce même budget de `4.5 ms/frame`.
- **Warm-up GPU progressif des textures (`SceneManager.stepTextureWarmup`) :**
  - Au lieu d'envoyer toutes les textures HD au GPU sur une seule frame, les textures sont placées dans `textureWarmupQueue` (`Set` dédupliqué par `uuid` borné à `MAX_UPLOADED_UUID_CACHE = 512`).
  - À chaque appel à `sceneManager.render()`, `stepTextureWarmup(2.2, 4)` appelle `renderer.initTexture(tex)` sur un maximum de **4 textures** dans une enveloppe de **`2.2 ms` par frame**.
- **Compilation asynchrone des shaders (`SceneManager.compileShadersAsync`) :**
  - Utilise `renderer.compileAsync(scene, camera)` (extension WebGL `KHR_parallel_shader_compile`) pour compiler les programmes GLSL hors du thread bloquant avant la fermeture de l'écran de chargement.
- **Mise en cache de la scène Overworld (`WorldRenderer.overworldCache`) :**
  - Lors de l'entrée dans un donjon, l'arbre complet de l'overworld (`Zone_overworld`), ses `InstancedMesh`, sa grille spatiale de chunks et ses références animées sont conservés en mémoire et simplement masqués (`root.visible = false`).
  - À la sortie du donjon, l'overworld est réaffiché instantanément (`overworldCacheHits++`, temps de reconstruction = `0 ms`).
- **Pré-filtrage des textures HD (`TextureRegistry.loadAllHdAssets`) :**
  - Les planches 2D historiques des monstres réguliers, des boss et des accessoires du monde (désormais intégralement rendus en 3D via `.glb`) sont exclues du préchargement PNG, réduisant le nombre de textures HD chargées à **moins de 80 fichiers** (vérifié par `tests/performanceOptimization.test.ts`).
- **Dirty-checking DOM dans l'UI (`src/ui/`) :**
  - `HudController` conserve un cache des valeurs affichées (`lastHpText`, `lastManaText`, `lastGoldText`, `lastQuestHeaderKey`, `lastTrackedContentKey`) et ne modifie `textContent` ou `style.width` que lorsque la valeur a réellement changé.
  - `MinimapController` pré-rend le fond statique de la zone (îles ou salles de donjon) dans un `<canvas>` hors-écran (`staticBgCanvas`) uniquement lors d'un changement de zone, et ne redessine à chaque frame que la fenêtre locale translatée et les marqueurs dynamiques.

### 4.3 Allocations mémoire, Object Pooling et Garbage Collection

Le projet applique une politique de **zéro allocation d'objets temporaires dans les boucles chaudes (`update` / `render`)** :

| Système | Taille des pools / buffers pré-alloués | Fichier |
| :--- | :--- | :--- |
| **Particules 3D (`EffectsRenderer`)** | `PARTICLE_POOL_SIZE = 320` sphères pré-allouées | `src/render/effectsRenderer.ts` |
| **Anneaux d'onde (`EffectsRenderer`)** | `RING_POOL_SIZE = 28` anneaux pré-alloués | `src/render/effectsRenderer.ts` |
| **Flipbooks VFX (`EffectsRenderer`)** | `FLIPBOOK_POOL_SIZE = 72` plans texturés pré-alloués | `src/render/effectsRenderer.ts` |
| **Décalcomanies d'impact (`EffectsRenderer`)** | `DECAL_POOL_SIZE = 32` disques au sol pré-alloués | `src/render/effectsRenderer.ts` |
| **Empreintes de pas (`EffectsRenderer`)** | `FOOTPRINT_POOL_SIZE = 48` disques pré-alloués | `src/render/effectsRenderer.ts` |
| **Sillage et embruns du navire (`ShipRenderer`)** | `WAKE_SEGMENTS = 36` sommets de ruban, `SPRAY_POOL_SIZE = 48` gouttelettes, `WIND_STREAK_COUNT = 6` rubans aériens | `src/render/shipRenderer.ts` |
| **Pluie et brume (`WeatherVfxRenderer`)** | `RAIN_COUNT = 520` instances, `SPRAY_MIST_COUNT = 84` instances (`Float32Array` pour positions, vitesses et phases) | `src/render/weatherSystem.ts` |
| **Faune (`WildlifeSystem`)** | `MAX_BIRDS = 36`, `MAX_BUTTERFLIES = 28`, `MAX_FIREFLIES = 32`, `MAX_CRITTERS = 22`, `MAX_DOLPHINS = 8` | `src/render/wildlifeSystem.ts` |
| **Textes flottants DOM (`FloatingTextManager`)** | Pool de nœuds `div.floating-text` réutilisés, plafonné à **`<= 45` éléments DOM** avec projection `worldToScreenInto` sans allocation d'objet | `src/render/floatingText.ts` |
| **Lumières ponctuelles (`SceneManager`)** | `MAX_ACTIVE_TORCH_LIGHTS = 8` `PointLight` + buffers `Int32Array(8)` et `Float32Array(8)` | `src/render/sceneManager.ts` |
| **Voix audio (`AudioVoicePool`)** | `28` slots de voix pré-alloués (configurable de `24` à `32`) avec éviction par priorité | `src/audio/audioVoicePool.ts` |
| **Solveur de cape (`CapeClothSolver`)** | Tableaux typés `Float32Array(143 * 3)` pour positions courantes, positions précédentes, normales et `Uint8Array(143)` pour sommets épinglés | `src/render/capePhysics.ts` |
| **Compactage de tableaux en place** | `updateTelegraphs()` dans `src/game/enemyAI.ts` compacte `state.telegraphs` en place via un index d'écriture `writeIdx` au lieu de `.filter()` | `src/game/enemyAI.ts` |

### 4.4 Systèmes de profiling et de monitoring

- Aucune interface de télémétrie ou compteur FPS n'est affichée dans l'UI joueur.
- Un pont d'instrumentation programmatique est exposé sur **`window.__CAT_QUEST__`** (`src/main.ts`) :
  - `getMetrics()` retourne : `fps`, `frameCount`, `drawCalls` (`renderer.info.render.calls`), `triangles` (`renderer.info.render.triangles`), `geometries` (`renderer.info.memory.geometries`), `gpuTextures` (`renderer.info.memory.textures`), `modelsLoadedCount`, `textureCount`, `worldPerf` (`chunkCount`, `visibleChunks`, `activePortalCount`, `overworldCacheHits`, `lastZoneLoadMs`, `pendingChunkBuilds`, `pendingModelUpgrades`) et `textureWarmup` (`queued`, `warmedCount`).
  - `getLightingDiagnostics()` retourne l'état complet des lumières, du SSAO, de l'IBL, de la météo, de la faune et de la cape.

---

## 5. Multithreading et calculs

### 5.1 Récapitulatif des mécanismes de parallélisation

| Mécanisme | Statut | Détails d'implémentation |
| :--- | :--- | :--- |
| **Web Workers** | **Implémenté** | `src/workers/worldSimulationWorker.ts` piloté par `WorldWorkerBridge` (`src/render/workerBridge.ts`). Instancié avec `new Worker(new URL('../workers/worldSimulationWorker.ts', import.meta.url), { type: 'module' })`. |
| **Transferable Objects (`ArrayBuffer`)** | **Implémenté** | Les résultats `Float32Array` du Web Worker sont transférés sans copie mémoire via `postMessage(response, [transforms.buffer])` et `postMessage(response, [positions.buffer])`. |
| **WebAssembly (Wasm)** | **Implémenté (Interne Three.js)** | Utilisé par `MeshoptDecoder` (`three/examples/jsm/libs/meshopt_decoder.module.js`) enregistré sur `GLTFLoader` dans `src/render/modelRegistry.ts`. |
| **Calculs GPU (Vertex Displacement Shaders)** | **Implémenté** | Déport sur le GPU (dans les vertex shaders) de l'animation des vagues de l'océan (`waterShader.ts`), du balancement au vent et du pliage au contact du héros de toute la végétation instanciée (`propShaders.ts`), et du gonflement des voiles du navire (`shipShaders.ts`). |
| **Tâches asynchrones (`Promise` / `async-await`)** | **Implémenté** | Utilisées pour le préchargement étagé des modèles `.glb` avec pauses coopératives `yieldMs` (`10 ms` en Stage 1, `90 ms` en Stage 2), le chargement des textures HD (`Image.decode()`), le décodage audio (`AudioContext.decodeAudioData`) et la compilation asynchrone des shaders (`renderer.compileAsync`). |
| **SharedArrayBuffer** | **Absent** | Non utilisé (permet au jeu de fonctionner sans en-têtes HTTP `Cross-Origin-Opener-Policy` / `Cross-Origin-Embedder-Policy`). |
| **Atomics** | **Absent** | Non utilisé. |
| **OffscreenCanvas** | **Absent** | Non utilisé. |
| **Compute Shaders (WebGPU)** | **Absent** | Non utilisé. |

### 5.2 Protocole et données échangées avec `worldSimulationWorker.ts`

Le Web Worker traite deux types de requêtes typées (`WorkerRequest` -> `WorkerResponse`) identifiées par un `requestId` :

1. **Génération de dispersion végétale par chunk (`type: 'scatter_chunk'`)** :
   - **Entrée envoyée au Worker :** `{ type: 'scatter_chunk', requestId, cx, cz, chunkSize, density, seed, biomeTag }`.
   - **Calcul exécuté par le Worker :** Génère de manière déterministe via un PRNG `mulberry32(hashSeed)` les positions, orientations, échelles, variantes et facteurs de teinte des touffes d'herbe/fleurs d'un chunk.
   - **Sortie renvoyée au thread principal (Transferable) :** `{ type: 'scatter_chunk_result', requestId, cx, cz, count, transforms: Float32Array }` où `transforms` est un tableau plat de **stride 6** (`[x, z, rotY, scale, variantIndex, tintFactor]`).
2. **Cinématique de patrouilles d'agents distants (`type: 'step_distant_patrols'`)** :
   - **Entrée envoyée au Worker :** `{ type: 'step_distant_patrols', requestId, dt, time, agents: Float32Array }` où `agents` est un tableau plat de **stride 4** (`[homeX, homeZ, phase, radius]`).
   - **Calcul exécuté par le Worker :** Calcule les orbites trigonométriques `(cos(angle), sin(angle * 0.85))` de chaque agent distant.
   - **Sortie renvoyée au thread principal (Transferable) :** `{ type: 'step_distant_patrols_result', requestId, positions: Float32Array }` de **stride 2** (`[x, z]`).
3. **Fallback synchrone :** Si `typeof Worker === 'undefined'` (environnement de test Node/Vitest) ou si l'instanciation échoue, `WorldWorkerBridge` bascule automatiquement sur les fonctions synchrones équivalentes `computeChunkScatterSync()` et `computeDistantPatrolsSync()` exportées par `worldSimulationWorker.ts`.

---

## 6. Physique et collisions

### 6.1 Moteur physique et gravité

- **Moteur physique :** Solveurs mathématiques déterministes écrits en TypeScript pur (`src/game/math.ts`, `src/game/gameEngine.ts`, `src/game/shipPhysics.ts`, `src/game/shorelineNavigation.ts`, `src/render/capePhysics.ts`). Aucune dépendance externe.
- **Gravité :**
  - **Déplacement terrestre :** Les entités évoluent sur le plan logique 2D `(x, z)` ; leur altitude visuelle `y` est évaluée analytiquement par `sampleOverworldGroundY(x, z)` (`src/render/worldRenderer.ts`) qui combine l'élévation conique/harmonique de chaque île, le profil de falaise/plage (`ISLAND_COAST_PROFILES`) et la rampe du quai d'embarquement.
  - **Sauts d'embarquement/débarquement :** Trajectoire parabolique analytique `evaluateParabolicJump(start, end, arcHeight, progress)` (`src/game/shorelineNavigation.ts`) avec une flèche verticale `arcHeight = 1.95 u` (embarquement) et `1.85 u` (débarquement) sur une durée de `0.42 s` / `0.44 s`.
  - **Cape 3D :** Gravité verticale descendante comprise entre `8.6 u/s²` (soie astral) et `12.8 u/s²` (brocart royal) dans `CapeClothSolver`.
  - **Particules et pluie :** Gravité balistique sur les particules d'impact (`src/render/effectsRenderer.ts`) et chute verticale de `-34 u/s²` sur la pluie (`src/render/weatherSystem.ts`).

### 6.2 Character Controller terrestre et détection des collisions (`src/game/gameEngine.ts`, `src/game/math.ts`)

- **Paramètres du joueur :** Rayon de collision `PLAYER_RADIUS = 0.42 u`, vitesse de marche `PLAYER_MOVE_SPEED = 7.4 u/s` (modulée par les bonus d'équipement et la météo), vitesse de roulade d'esquive `DODGE_SPEED = 14.5 u/s` pendant `DODGE_DURATION = 0.28 s` (invulnérabilité `DODGE_INVULN_DURATION = 0.24 s`).
- **Résolution des collisions terrestres (`resolvePositionInCurrentZone`) :**
  1. **En Overworld :**
     - **Clamping côtier d'île :** Si le joueur est sur l'île principale (`felingard`), sa position est contrainte à l'intérieur du contour polaire organique `clampToIsland(x, z, margin)` (`radiusAtAngle(angle)` combinant 3 harmoniques trigonométriques autour de `ISLAND_RADIUS = 56 u`, avec extension sur la péninsule du port). Sur les 7 autres îles, `clampToNewIsland(x, z, island, margin)` applique le contour harmonique propre à l'île (`islandRadiusAtAngle`).
     - **Cercle contre Cercle (`resolveCircleCircle`) :** Test et projection contre tous les bâtiments (`building.colliderRadius`), accessoires solides (`prop.colliderRadius`), PNJ (`radius = 0.55 u`), coffres non ouverts (`radius = 0.55 u`) et le mât de la balise de quête (`radius = 0.48 u`).
  2. **En Donjon :**
     - **Clamping d'enceinte :** Maintien dans les bornes globales `[-halfW + r, halfW - r] × [-halfH + r, halfH - r]`.
     - **Cercle contre AABB (`resolveCircleAABB`) :** Test et répulsion sur l'axe de pénétration minimale contre chaque segment de mur rectangulaire `WallRect` (`x, z, w, h`) du donjon.
     - **Cercle contre Cercle :** Répulsion contre les piliers structurels (`DUNGEON_PILLAR_RADIUS = 0.72 u`) et les coffres fermés (`radius = 0.65 u`).

### 6.3 Physique navale, SDF côtier et Fixed Timestep (`src/game/shipPhysics.ts`, `src/game/shorelineNavigation.ts`)

- **Sous-pas fixe (Fixed Timestep) :**
  - `fixedSubstepSec = 1 / 120 s` (`8.333 ms`), `maxFrameDtSec = 0.05 s`.
  - **Garde anti-tunneling :** Si la vitesse courante multipliée par le pas dépasse `maxSubstepDisplacement = 0.30 u`, le sous-pas est automatiquement subdivisé (`substeps = ceil(dt / effectiveStep)`).
- **Modèle hydro-cinématique (`stepShipPhysics`) :**
  - Vitesse maximale avant : `13.5 u/s` ; vitesse maximale arrière : `4.2 u/s`.
  - Accélération avant : `11.0 u/s²` ; freinage actif : `16.0 u/s²` ; accélération arrière : `5.5 u/s²`.
  - Traînée hydrodynamique combinée linéaire (`1.45 s⁻¹`) et quadratique (`0.045 u⁻¹`).
  - **Transition avant -> arrière réaliste :** Lorsqu'on appuie sur arrière alors que le navire avance (`forwardSpeed > 0`), le navire freine d'abord jusqu'à `0 u/s`, marque une pause d'engagement de `reverseEngageDelaySec = 0.18 s`, puis engage la marche arrière.
  - **Gouvernail à réponse C¹ (`computeTurnSpeedFactor`) :** Capacité de rotation minimale à l'arrêt (`minTurnFactorAtZeroSpeed = 0.22`) croissant de manière lisse avec la vitesse, avec inversion du lacet en marche arrière.
  - **Oscillation secondaire de la coque :** Calcul déterministe du roulis (`rollAngle`), du tangage (`pitchAngle`) et du pilonnement vertical (`bobOffset`) transmis au `ShipRenderer`.
- **Champ de distance signée côtier (`sampleShorelineField`) :**
  - Évalue la distance signée exacte entre un point `(x, z)` et les 8 îles de l'archipel :
    - **Broadphase :** Élagage par cercle englobant `coarseThreshold = island.radius + MAX_ISLAND_HARMONIC_PAD (6.2) + 45`.
    - **Narrowphase :** Raffinement de Newton en **3 itérations** sur la courbe polaire $R(\theta)$ de chaque île en utilisant les dérivées analytiques première et seconde `islandRadiusDerivatives(angle, island)` pour trouver le point côtier orthogonal exact, la normale sortante `(normalX, normalZ)` et la tangente `(tangentX, tangentZ)`.
- **Collision de coque orientée à 11 points (`resolveShipCoastCollision`) :**
  - Le navire est modélisé par un gabarit orienté (`halfLength = 2.55 u`, `halfWidth = 1.40 u`, `safetyMargin = 0.45 u`) échantillonné sur **11 points de contrôle** (proue, épaules bâbord/tribord, flancs avant, milieu, flancs arrière, hanches, poupe et quille centrale).
  - Jusqu'à **4 itérations de projection positionnelle** (`maxCollisionResolveIterations = 4`) repoussent la coque hors des côtes et projettent le vecteur vitesse sur la tangente côtière (glissement fluide le long du rivage avec friction `coastalSlideFriction = 0.14`).
  - Aux frontières de l'océan (`146 u` à `152 u`), un courant de rappel progressif (`applyOceanWorldBounds`) ramène le navire vers l'intérieur de la carte sans rebond brutal.

### 6.4 Nombre et types de corps physiques dans le monde

| Type de corps / collisionneur | Forme géométrique | Quantité dans le monde |
| :--- | :--- | :--- |
| **Îles (Côtes SDF)** | Contour polaire harmonique $R(\theta)$ raffiné par Newton | **8** îles (`felingard`, `tropical`, `mountain`, `mystic`, `wild`, `archipelago`, `desert`, `volcanic`) |
| **Navire joueur** | Coque orientée à **11 points de contrôle** (`5.10 × 2.80 u`) | **1** navire |
| **Héros joueur** | Cercle 2D (`r = 0.42 u`) | **1** joueur |
| **Bâtiments Overworld** | Cercle 2D (`r = 1.8 .. 3.0 u`) | **8** bâtiments au village de Félingard |
| **Accessoires solides Overworld (`props`)** | Cercle 2D (`r = 0.45 .. 1.35 u`) | **~240** arbres, rochers, ruines et totems collidables générés dans `src/data/worldData.ts` |
| **PNJ, Coffres, Portails, Cristaux** | Cercle 2D (`r = 0.55 .. 1.25 u`) | **3** PNJ, **22** coffres (10 overworld + 12 donjons), **6** portails, **12** cristaux de soin |
| **Murs de donjons (`WallRect`)** | Boîtes AABB 2D (`x, z, w, h`) | **12 à 18** segments de murs par donjon (**6** donjons au total) |
| **Piliers et Pièges de donjons** | Cercle 2D (`r = 0.72 u` piliers, `r = 0.85 .. 1.1 u` pièges) | **4 à 8** piliers et **3 à 6** pièges par donjon |
| **Ennemis et Boss** | Cercle 2D (`r = 0.45 .. 1.55 u`) | **~38** ennemis en overworld (répartis en camps) + **8 à 14** ennemis et **1** boss par donjon |
| **Cape textile du héros** | Maillage souple Verlet 3D (**143** particules, **240** triangles, barrière dorsale + sol) | **1** maillage dynamique |

---

## 7. IA et entités

### 7.1 Architecture des entités et absence d'ECS

- **Modèle architectural :** Architecture orientée données déclaratives + instances typées (pas de framework ECS générique à bitmasks).
  - Les archétypes statiques des **18 types d'ennemis** (12 monstres réguliers + 6 boss) sont définis dans `ENEMIES` (`Record<EnemyId, EnemyDef>` dans `src/data/enemiesData.ts`).
  - L'état dynamique de chaque ennemi actif est stocké dans `state.enemies` (`EnemyInstance[]` défini dans `src/game/types.ts`).
- **Fréquence de mise à jour :** Tous les ennemis de la zone active (`state.currentZone`), les télégraphes, les projectiles ennemis, les zones de danger au sol (`HazardZone`) et les pièges de donjon sont mis à jour à chaque frame de simulation dans `src/game/enemyAI.ts`.

### 7.2 Machine à états finis (FSM) des ennemis (`src/game/enemyAI.ts`)

Chaque `EnemyInstance` possède un état `aiState: EnemyAIState` parmi 6 états principaux, complétés par deux sous-états spéciaux :

```text
[disguised (Mimic uniquement)] ──(proximité joueur < 2.3 u ou dégât)──► [chase]
[idle] ◄──(timer)──► [patrol] ──(distance joueur <= aggroRange)──► [chase]
[chase] ──(distance > leashRange ou joueur dans VILLAGE_SAFE_ZONE)──► [patrol (retour homeX/homeZ)]
[chase] ──(portée atteinte & attackCooldown <= 0)──► [windup (création TelegraphInstance)]
[windup] ──(stateTimer <= 0 : exécution de l'attaque)──► [recover]
[recover] ──(stateTimer <= 0)──► [chase]
[Tout état] ──(stagger >= maxStagger sur un Boss)──► [staggeredTimer > 0 (étourdi)]
[Tout état] ──(hp <= 0)──► [dead]
```

### 7.3 Détection du joueur, navigation et comportements de combat

- **Détection et Leash :**
  - Rayon d'aggro (`aggroRange`) : de `8.8 u` (monstres communs) à `16.0 u` (boss).
  - Rayon d'abandon (`leashRange`) : de `12.5 u` à `24.0 u` depuis le point d'origine `(homeX, homeZ)`. Si dépassé, l'ennemi retourne vers son spawn et régénère lentement ses PV.
  - **Zone de sécurité du village (`VILLAGE_SAFE_ZONE`) :** Un cercle de rayon `15.5 u` autour du centre du village de Félingard `(0, 12)` est interdit aux ennemis ; tout ennemi qui s'en approche est repoussé et perd l'aggro.
- **Navigation et évitement :**
  - Pas de grille A* ni de NavMesh : navigation par vecteur directionnel direct vers le joueur combiné à une force de **répulsion inter-ennemis** (évite l'empilement des monstres au corps-à-corps) et au solveur de collision glissant `resolvePosition` (contournement des murs AABB, piliers et obstacles circulaires).
  - En état `patrol`, l'ennemi décrit une orbite sinusoïdale douce autour de `(homeX, homeZ)` paramétrée par sa graine de phase `seedPhase`.
- **Patterns d'attaque (`AttackPatternDef`) et Télégraphes :**
  - Chaque ennemi dispose de 1 à 4 patterns d'attaque pondérés par portée et temps de recharge.
  - Pendant la phase `windup`, un `TelegraphInstance` (`shape: 'circle' | 'cone' | 'line' | 'ring'`) est créé au sol pour avertir visuellement le joueur.
  - À l'expiration du `windup`, l'attaque résout :
    - Des dégâts géométriques directs (disque AoE, cône directionnel, ligne de charge, anneau sismique où seul le bord blesse).
    - Des bonds/charges physiques (`dashDistance`) déplaçant l'ennemi le long de son axe de visée.
    - Des tirs de projectiles (`EnemyProjectile` avec vitesse, portée, couleur et effet de statut).
    - Des flaques persistantes au sol (`HazardZone` de type `'magma' | 'poison' | 'frost' | 'void'`) infligeant des dégâts périodiques (`tickInterval`).
    - Des frappes multiples en rafale (`multiHitCount`, `multiHitInterval`).
- **Mécaniques spécifiques des 6 Boss (`specter_lord`, `kraken_lets`, `abyssal_siren`, `404_sphinx`, `frost_jarl`, `drak_miaou`) :**
  - **Passage en Phase 2 (`bossEnteredPhaseTwo`) :** Déclenché automatiquement lorsque les PV d'un boss passent sous **50 % (`hp <= maxHp * 0.5`)**. Déclenche une onde de choc, une régénération/accélération des patterns, un changement de teinte visuelle et, pour le boss final Drak-Miaou, le basculement sur le thème musical `boss_phase2.ogg` et l'effet de distorsion thermique plein écran.
  - **Jauge de Stagger (`stagger` / `maxStagger`) :** Les coups lourds (3e coup du combo et sorts) remplissent la jauge d'étourdissement du boss. Lorsqu'elle atteint `maxStagger`, le boss est interrompu (ses télégraphes actifs sont annulés) et reste vulnérable pendant `staggeredTimer = 3.2 s`.

### 7.4 Compagnon, PNJ et Faune

- **Compagnon (`Miaou-sprit`, `updateCompanion` dans `src/game/gameEngine.ts`) :**
  - Entité volante suivant le héros avec un ressort amorti et une orbite flottante (`mode: 'follow'`).
  - Bascule automatiquement en **`mode: 'guide'`** lorsqu'un coffre fermé, un cristal de soin (si le joueur est blessé) ou un portail de donjon se trouve à proximité, se déplaçant vers la cible pour attirer l'attention du joueur.
  - Émet des bulles de dialogue contextuelles (`calloutText`) lors des coups critiques, de l'entrée dans une salle de boss ou de la découverte d'un trésor.
- **PNJ (`src/data/worldData.ts`) :** 3 PNJ interactifs au village (`mayor_moustache` / Maire Mai, `kit_chat` le forgeron, `innkeeper` l'aubergiste) gérant les dialogues de campagne, la boutique et la forge.
- **Faune ambiante (`src/render/wildlifeSystem.ts`) :** 5 populations d'agents autonomes purement visuels :
  - Oiseaux marins en vol orbital avec battement d'ailes.
  - Papillons diurnes (masqués la nuit et sous la pluie).
  - Lucioles nocturnes/forestières pulsantes.
  - Petits animaux terrestres (`critters`) qui broutent, fuient à grande vitesse lorsque le héros s'approche à moins de `6.5 u`, et rebondissent contre la côte via `sampleShorelineField` pour ne jamais entrer dans l'eau.
  - Dauphins accompagnant le navire en mer par sauts paraboliques hors de l'eau lorsque `sailing.isAboard` est actif.

---

## 8. Monde et environnement

### 8.1 Organisation générale du monde

Le monde est composé de **7 zones (`ZoneId`)** :
1. **`overworld` (Archipel de Félingard)** :
   - Océan ouvert de **`304 × 304` unités monde** (`OVERWORLD_HALF_SIZE = 152 u`).
   - Comprend **8 îles** définies dans `src/data/worldIslands.ts` :
     1. **`felingard` (Île principale)** : Centre `(0, 0)`, rayon `56 u`, prairies verdoyantes, village, port maritime, ruines, forêt de l'est et terres brûlées du nord.
     2. **`tropical` (Atoll des Moustaches)** : Centre `(95, 78)`, rayon `22 u`, biome plage/palmiers (Niv. 2).
     3. **`archipelago` (Archipel des Quatre-Griffes)** : Centre `(38, 108)`, rayon `18 u`, biome lagon/récifs (Niv. 3).
     4. **`wild` (Jungle de Ronron-Vert)** : Centre `(-98, 72)`, rayon `24 u`, biome jungle dense (Niv. 4).
     5. **`mystic` (Île de Clair-de-Lune)** : Centre `(-105, -25)`, rayon `21 u`, biome forêt cristalline/champignons géants (Niv. 5).
     6. **`desert` (Dunes de Sablpatte)** : Centre `(102, -55)`, rayon `24 u`, biome désertique/pyramides (Niv. 7).
     7. **`mountain` (Pic de Givremuseau)** : Centre `(-82, -102)`, rayon `23 u`, biome alpin enneigé (Niv. 8).
     8. **`volcanic` (Caldeira de Drak-Miaou)** : Centre `(45, -112)`, rayon `23 u`, biome volcanique/basalte (Niv. 10).
2. **6 Donjons intérieurs (`src/data/dungeonsData.ts`)** :
   - `dungeon_ghost_cave` (*Crypte des Chuchotements*, Niv. 2, Boss : *Seigneur Spectre*)
   - `dungeon_corsair_cove` (*Crique des Corsaires*, Niv. 3, Boss : *Kraken-Lets*)
   - `dungeon_sunken_sanctum` (*Sanctuaire Englouti*, Niv. 5, Boss : *Sirène Abyssale*)
   - `dungeon_sphinx_tomb` (*Tombeau du Sphinx 404*, Niv. 7, Boss : *Sphinx 404*)
   - `dungeon_frost_forge` (*Forge de Givremuseau*, Niv. 8, Boss : *Jarl de Givre*)
   - `dungeon_dragon_lair` (*Antre de Drak-Miaou*, Niv. 10, Boss : *Drak-Miaou*)

### 8.2 Système de chunks, streaming et gestion des objets éloignés (`src/render/worldRenderer.ts`, `src/game/spatialHash.ts`)

- **Découpage spatial :** L'overworld est partitionné en chunks carrés de **`44 × 44` unités** (`CHUNK_SIZE = 44`) indexés dans une grille de hachage spatial 2D `SpatialHashGrid<ChunkVisualBucket>`.
- **Contenu d'un `ChunkVisualBucket` :**
  - `group` (`THREE.Group`) : Bâtiments, grands éléments structurels et lumières du chunk.
  - `detailGroup` (`THREE.Group`) : Végétation secondaire, fleurs, buissons et petits accessoires.
  - `lights` : Liste des sources lumineuses locales rattachées au chunk.
- **Streaming et préchargement :**
  - Les chunks proches du point d'apparition (`<= 94.6 u`) sont construits immédiatement lors de `loadZone('overworld')`.
  - Les chunks éloignés sont mis en file d'attente (`pendingChunkBuildQueue`) et construits à raison de **`4.5 ms` maximum par frame**.
- **Culling et LOD des objets éloignés (`WorldRenderer.update`) :**
  - Seuls les chunks compris dans un rayon de `ACTIVE_CHUNK_RADIUS = 3` (`7 × 7` chunks autour du centre caméra) sont évalués ; tous les chunks hors de ce rayon ont `bucket.group.visible = false`.
  - À l'intérieur du rayon actif, `resolveLodTier(distance)` ajuste la visibilité :
    - `high` (`<= 42 u`) et `medium` (`<= 86 u`) : `group.visible = true` et `detailGroup.visible = true`.
    - `low` (`<= 155 u`) : `group.visible = true` et `detailGroup.visible = false` (masquage des détails fins).
    - `culled` (`> 155 u`) : `group.visible = false`.

### 8.3 Génération procédurale et transitions entre zones

- **Génération procédurale déterministe :**
  - Utilise exclusivement le générateur pseudo-aléatoire déterministe `mulberry32(seed)` (`src/game/math.ts`) avec des graines fixes.
  - Les contours des 8 îles, le relief topographique (collines, falaises côtières, plages en pente douce, chemin pavé du village, rampe du quai), la répartition des arbres/rochers/fleurs et les dalles fissurées des donjons sont générés procéduralement de façon identique à chaque exécution.
- **Transitions entre zones :**
  - L'entrée dans un portail de donjon déclenche un événement `zone_changed` et une transition visuelle DOM (`screensController.triggerZoneTransition`).
  - `WorldRenderer.loadZone(newZone)` masque l'overworld mis en cache (`overworldCache.root.visible = false`) et construit le groupe du donjon.
  - `ensureDungeonAssetsLoaded(newZone)` (`src/main.ts`) charge à la demande uniquement les modèles 3D `.glb` spécifiques au thème du donjon visité (`DUNGEON_MODELS_BY_ZONE`), puis appelle `worldRenderer.refreshZoneModels()` et `entityRenderer.invalidateModels()`.
  - En overworld, les ennemis éliminés réapparaissent automatiquement après `OVERWORLD_RESPAWN_TIME = 45 s`.

---

## 9. Assets et ressources

### 9.1 Recensement quantitatif exact des assets (`public/assets/`)

L'inspection directe du système de fichiers recense **495 fichiers** dans `public/assets/` :

| Catégorie d'asset | Format | Nombre de fichiers | Taille disque totale | Emplacement |
| :--- | :--- | :--- | :--- | :--- |
| **Modèles 3D** | `.glb` (GLTF 2.0 binaire) | **96** fichiers (52 catalogue + 44 externes) | **61,17 Mo** | `public/assets/models/{buildings,characters,dungeons,external,nature,props,weapons}/` |
| **Sprites & Textures PNG** | `.png` (RGBA 32 bits) | **136** fichiers (123 sprites + 13 textures PBR) | **74,67 Mo** | `public/assets/sprites/**`, `public/assets/textures/**` |
| **Textures de terrain WebP** | `.webp` | **18** fichiers | **~3,4 Mo** | `public/assets/textures/terrain/` |
| **Textures additionnelles JPG** | `.jpg` | **1** fichier | **~0,6 Mo** | `asset-library/Textures/PBR/rock_wall_02_diff_1k.jpg` |
| **Musiques** | `.ogg` (Ogg Vorbis) | **8** pistes | **18,42 Mo** (total audio `.ogg`) | `public/assets/audio/music/` |
| **Effets sonores (SFX)** | `.ogg` (Ogg Vorbis) | **229** fichiers (répartis en 107 groupes logiques) | *(inclus dans les 18,42 Mo ci-dessus)* | `public/assets/audio/sfx/{ambient,combat,footsteps,impacts,loot,monsters,status,ui,weapons}/` |
| **Manifestes & Docs** | `.json`, `.md`, `.txt` | **7** fichiers | **< 0,1 Mo** | `public/assets/animations_manifest.json`, `public/assets/aistudio/*` |

### 9.2 Détails techniques des modèles 3D, textures, matériaux et audio

- **Modèles 3D (`.glb`) :**
  - Sur les **96 fichiers `.glb`** présents sur disque :
    - **15 modèles** embarquent des animations squelettiques GLTF natives (**185 `AnimationClip`s** au total).
    - **20 modèles** contiennent des structures `SkinnedMesh` / `Skin` GLTF.
  - **Compression géométrique :** `GLTFLoader` dans `src/render/modelRegistry.ts` est configuré avec `DRACOLoader` (`/assets/draco/`), `KTX2Loader` (`/assets/basis/`) et `MeshoptDecoder`. Les en-têtes des 96 fichiers `.glb` actuels sont stockés en binaire standard GLB sans extension `EXT_meshopt_compression` active.
- **Résolutions mesurées des 136 textures `.png` :**
  - `512 × 512` : **39** fichiers (accessoires, équipements, icônes, tuiles PBR)
  - `256 × 256` : **25** fichiers (icônes UI, objets, équipements)
  - `1024 × 1024` : **24** fichiers (cartes PBR terrain/eau, flipbooks VFX, monstres HD)
  - `128 × 128` : **22** fichiers (icônes et particules)
  - `96 × 96` : **5** fichiers (mini-sprites)
  - `3840 × 3456` : **4** fichiers (planches d'animation 8 directions 30 FPS du héros : `hero_body_walk`, `hero_body_idle`, etc.)
  - `2560 × 2304` : **4** fichiers (planches d'animation 8 directions du héros : `attack`, `roll`, `hurt`)
  - `3072 × 2560` : **3** fichiers (planches d'animation 8 directions du héros)
  - `2560 × 1536` : **2** fichiers (planches d'animation 8 directions du héros)
  - `1280 × 768` : **2** fichiers (planches PNJ)
  - Autres résolutions unitaires (`3456 × 1920`, `1536 × 1280`, `1024 × 512`, `896 × 512`, `768 × 640`, `1020 × 1020`) : **6** fichiers.
- **Textures de terrain `.webp` (18 fichiers dans `public/assets/textures/terrain/`) :**
  - Sets PBR complets (`albedo`, `normal`, `roughness`, `ao`, `height`) pour `aerial_grass_rock`, `coast_sand_rocks_02`, ` cobblestone_floor_04`, `forrest_ground_01`.
- **Nombre de matériaux en scène :**
  - `TextureRegistry` gère **10 matériaux de surface PBR** (`grass_Biome`, `dirt_Road`, `coast_Sand`, `cliff_Rock`, `cobble_Village`, `dungeon_Stone`, `dungeon_Crypt`, `dungeon_Ice`, `dungeon_Lava`, `wood_Dock`).
  - `WorldRenderer`, `ShipRenderer`, `EntityRenderer` et `EffectsRenderer` partagent leurs instances `THREE.Material` au niveau des pools d'instanciation et des prototypes fusionnés.

### 9.3 Systèmes de chargement, de cache et de partage des ressources

- **`ModelRegistry` (`src/render/modelRegistry.ts`) :**
  - Maintient un cache `templates: Map<ModelKey, ModelTemplate>` et une table de déduplication des téléchargements en cours `loadingPromises: Map<ModelKey, Promise<ModelTemplate>>`.
  - Lors de l'instanciation (`instantiate(key)`), clone la scène via `SkeletonUtils.clone(template.scene)` si le modèle possède des animations/skins, ou via `.clone(true)` standard sinon.
  - En cas d'absence d'un fichier `.glb` ou en environnement de test sans WebGL, génère un maillage 3D procédural de secours (`createProceduralFallback`) mis en cache dans `fallbackCache`.
- **`TextureRegistry` (`src/art/textureRegistry.ts`) :**
  - Maintient des caches en mémoire (`characterCache`, `monsterCache`, `equipmentCache`, `fittedArmorCache`, `propCache`, `uiCache`, `pbrSurfaceCache`, `hdTextureCache`, `characterClipCache`, `monsterClipCache`).
  - Découpe les grandes planches d'animation 8 directions en sous-textures légères (`cloneSheetFrame`) qui **partagent toutes la même image source HTML/GPU** en ne modifiant que `texture.offset` et `texture.repeat`.

---

## 10. Animations

Le jeu combine **5 systèmes d'animation complémentaires** :

### 10.1 Animation 2.5D multi-couches du héros et rig d'équipement à 15 os

- **Planches de corps 8 directions à 30 FPS (`src/art/textureRegistry.ts`, `src/game/heroDirection.ts`) :**
  - Le corps du héros est animé sur **8 directions octogonales** (`N, NE, E, SE, S, SW, W, NW`) avec hystérésis angulaire de `7°` et anti-rebond temporel (`36 ms`) pour éviter le papillotement diagonal.
  - **7 états d'animation** : `idle` (8 frames, 8 FPS), `walk` (36 frames, 30 FPS), `jump` (24 frames, 30 FPS), `attack` (24 frames, 30 FPS), `roll` (20 frames, 30 FPS), `hurt` (16 frames, 24 FPS), `death` (25 frames, 20 FPS).
- **Squelette 2D hiérarchique à 15 os (`solveHeroSkeletonPose` dans `src/art/equipmentRig.ts`) :**
  - Calcule à chaque frame les transformations monde 2D de **15 os** : `root`, `pelvis`, `spine_lower`, `spine_upper`, `neck`, `head`, `ear_l`, `ear_r`, `shoulder_l`, `hand_l`, `shoulder_r`, `hand_r`, `hip_l`, `hip_r`, `tail_base`.
  - Pilote **7 couches de plans 3D triées en profondeur** autour du corps (`backWeaponPlane`, `capeMesh`, `bodyPlane`, `armorPlane`, `helmetPlane`, `shieldPlane`, `frontWeaponPlane`) en utilisant les calibrations individuelles des 27 pièces d'équipement (`WEAPON_CALIBRATIONS`, `ARMOR_CALIBRATIONS`, `HELMET_CALIBRATIONS`).
  - Synchronise les uniformes shader `uHeroTorsoMask` et `uHeroHeadMask` (`src/render/spriteLighting.ts`) pour effacer par superellipse les oreilles ou le torse 2D sous le casque et le plastron équipés.

### 10.2 `THREE.AnimationMixer`, `AnimationClips`, `Skeletons` et `SkinnedMesh` GLTF

- Pour tous les modèles 3D `.glb` possédant des `AnimationClip`s natifs (`template.animations.length > 0`, soit 15 modèles et 185 clips), `EntityRenderer` instancie un `THREE.AnimationMixer(mesh)`.
- **Sélection et interpolation (`findClip` dans `src/render/entityRenderer.ts`) :**
  - Associe dynamiquement l'état de l'entité (`idle`, `patrol`/`chase`, `windup`/`attack`, `hurt`, `dead`) aux clips GLTF par correspondance de mots-clés (`Idle`, `Walk`, `Run`, `Gallop`, `Attack`, `Bite`, `Punch`, `HitRecieve`, `Death`, `Jump`, `Survey`).
  - Les transitions entre clips utilisent un **crossfade temporel lisse de `0.18 s`** (`currentAction.fadeOut(0.18)` et `nextAction.reset().fadeIn(0.18).play()`).
  - La vitesse de lecture (`mixer.timeScale`) est modulée dynamiquement selon l'état (`1.35` en poursuite, `1.5` en attaque, `0.35` lorsque l'ennemi est ralenti/gelé).

### 10.3 Rigs squelettiques 3D procéduraux (`src/render/proceduralRigBuilder.ts`, `src/render/entityRenderer.ts`)

Pour les modèles 3D statiques ou nécessitant une biomécanique dédiée, le moteur construit à la volée des `THREE.SkinnedMesh` et `THREE.Skeleton` procéduraux :

| Rig procédural | Nombre d'os / nœuds | Fonctionnalités biomécaniques implémentées |
| :--- | :--- | :--- |
| **Loup (`attachProceduralWolfRig` / `updateWolfSegmentedRig`)** | **24 os** (`WolfRig_Root`, `Spine_Pelvis`, `Spine_Mid`, `Spine_Chest`, `Neck`, `Head`, `Jaw`, `Tail_Base`, `Tail_Mid`, `Tail_Tip`, `Ear_L`, `Ear_R`, et 4 pattes à 3 segments `Hip`/`Knee`/`Paw`) | Partitionnement topologique du maillage en 18 régions anatomiques avec capsules d'articulation sphériques (zéro déchirure de maillage), dynamique de ressort sous-amorti par os (`velRotX/Y/Z`), trot quadrupède diagonal, bond d'attaque en 3 sous-phases (accroupissement préparatoire, détente balistique avec morsure `Jaw`, réception amortie), balayage caudal continu et recul d'impact (`hurtTime`). |
| **Slime (`attachProceduralSlimeRig` / `updateSlimeSegmentedRig`)** | **9 os** (`SlimeRig_Root`, `Core`, `BasalRing`, `Crown`, `Nucleus`, `Cheek_L`, `Cheek_R`, `Pseudopod_Front`, `Trailing_Tail`) | Conversion en `SkinnedMesh` hydrostatique à 4 influences d'os par sommet, conservation du volume ($S_x \cdot S_z = S_y^{-1}$), ondes capillaires de surface multi-fréquences, noyau interne flottant en retard de phase, succion basale au sol, pseudopode frontal d'attaque par fouet balistique et dynamique masse-ressort amortie. |
| **Maire Mai / PNJ (`extractMaiSegmentedRig` / `updateMaiRealisticRig`)** | **Multi-segments** (`head`, `hat`, `torso`, `armL`, `armR`, `cane`, `tail`, `legL`, `legR`, `cape`, `beard`) | Respiration thoracique continue, balancement du bâton, gestuelle de salutation et d'élocution lorsque le joueur dialogue avec le PNJ, clignement et inclinaison du chapeau. |
| **Ennemis 3D génériques (`attachProceduralLimbRig` / `updateProceduralLimbRig`)** | **7 os** (`ProcRig_Root`, `Hip_L`, `Hip_R`, `Shoulder_L`, `Shoulder_R`, `Spine`, `Head`) | Skinning automatique par boîtes englobantes normalisées des modèles `.glb` dépourvus de squelette GLTF, permettant l'articulation des jambes, des bras, du buste et de la tête pendant la marche et le combat. |

### 10.4 Physique textile de la cape et animations simultanées

- **Cape Verlet 3D (`CapeClothSolver` / `CapeClothMesh` dans `src/render/capePhysics.ts`) :**
  - Grille de **`11 × 13 = 143` sommets** (`240` triangles) attachée aux épaules du héros.
  - Intègre la vélocité du héros, le vent météo, la turbulence aérodynamique (ondes de flottement horizontales et verticales), le soulèvement lors des roulades/sauts et une barrière de collision dorsale empêchant la cape de traverser le sprite du héros.
- **Animations simultanées :** Le moteur exécute simultanément à chaque frame l'animation 2.5D du héros + son rig d'équipement 15 os + sa cape Verlet 143 sommets, les `AnimationMixer` et rigs procéduraux de tous les ennemis/PNJ visibles, les shaders de vent de la végétation et des voiles, les 5 systèmes instanciés de faune et les flipbooks VFX.

---

## 11. Mémoire et ressources

### 11.1 Allocation, libération et `.dispose()` des objets Three.js

- **Méthodes `.dispose()` explicites :** Implémentées sur **`SceneManager`**, **`WorldRenderer`**, **`EntityRenderer`**, **`EffectsRenderer`**, **`ShipRenderer`**, **`WeatherVfxRenderer`**, **`WildlifeSystem`**, **`FloatingTextManager`**, **`TextureRegistry`**, **`ModelRegistry`**, **`AudioEngine`**, **`WorldWorkerBridge`** et les 4 contrôleurs UI.
- **Suivi des ressources de zone (`WorldRenderer.zoneDisposables`) :**
  - Chaque géométrie, matériau ou texture créé spécifiquement pour une zone est enregistré via `this.trackDisposable(resource)`.
  - Lors d'un changement de zone (`clearCurrentZone`), seuls les `zoneDisposables` de la zone quittée sont détruits via `.dispose()`, tout en préservant les textures partagées de `TextureRegistry`, les modèles partagés de `ModelRegistry` et le cache `overworldCache`.
- **Libération des entités éliminées (`EntityRenderer`) :**
  - Lorsqu'un ennemi meurt et disparaît de `state.enemies`, `EntityRenderer` arrête son `AnimationMixer` (`mixer.stopAllAction()`, `mixer.uncacheRoot(mesh)`), retire son groupe de la scène et appelle `disposeObject3D(group)` sur ses géométries et matériaux clonés.
- **Retraite des textures procédurales remplacées (`TextureRegistry.retiredTextures`) :**
  - Lorsqu'une texture PNG HD asynchrone remplace une texture Canvas2D procédurale de secours, l'ancienne texture n'est pas détruite brutalement pendant un draw call : elle est déplacée dans `retiredTextures` et libérée proprement lors de `textureRegistry.dispose()`.

### 11.2 Nettoyage des événements, timers et gestion des erreurs

- **Nettoyage des événements DOM et timers :**
  - Tous les écouteurs `addEventListener` (`resize`, clavier, souris, tactile, boutons UI) et `setTimeout` sont nettoyés dans les méthodes `.dispose()` respectives et reliés à `window.addEventListener('pagehide', cleanup, { once: true })` dans `src/main.ts`.
- **Gestion des erreurs de chargement :**
  - **Modèles 3D (`ModelRegistry`) :** Tout échec de `fetch` ou de parsing `.glb` est intercepté (`try / catch`) et bascule de manière transparente sur `createProceduralFallback(key)` sans interrompre le jeu.
  - **Textures HD (`TextureRegistry`) :** Tout échec de chargement d'une image PNG conserve la texture procédurale Canvas2D déjà présente en mémoire.
  - **Audio (`AudioEngine` / `LocalMusicPlayer`) :** Si un fichier `.ogg` échoue à charger ou si l'autoplay navigateur est bloqué avant interaction utilisateur, le moteur bascule automatiquement sur le synthétiseur Web Audio procédural (`sfxSynth.ts`).
  - **Sauvegarde (`saveSystem.ts`) :** `loadGame()` valide la structure JSON, vérifie la version et fusionne avec un état par défaut sain en cas de JSON corrompu ou de quota `localStorage` dépassé.
- **Gestion du contexte WebGL :**
  - **Implémenté :** Détection des rastériseurs logiciels (`isSoftwareRendererName`), vérification de `WebGL2` et des extensions `EXT_color_buffer_float` / `EXT_color_buffer_half_float` avec bloc `try / catch` de repli dans `initPostProcessing()`.
  - **Absent :** Aucun écouteur d'événement `webglcontextlost` ou `webglcontextrestored` n'est enregistré sur `renderer.domElement`.

---

## 12. Configuration navigateur et build

### 12.1 Configuration Vite (`/vite.config.ts`) et TypeScript (`/tsconfig.json`)

- **Base path :** `base: './'` (chemins relatifs permettant l'exécution depuis n'importe quel sous-dossier web ou depuis le wrapper desktop C#).
- **Serveur de développement :** `port: 3000`, `host: '0.0.0.0'`, `open: false`, HMR désactivable via `process.env.DISABLE_HMR === 'true'`.
- **Configuration de build production :**
  - `target: 'es2022'`
  - `sourcemap: true`
  - **Plugin personnalisé `externalModelsManifestPlugin()` :** Scanne récursivement `public/assets/models/external/` pour exposer `/assets/models/external-manifest.json` en développement (middleware Connect) et l'émettre dans le bundle final lors de `generateBundle()`.
- **Code Splitting, Lazy Loading et Tree Shaking :**
  - **Tree Shaking :** Activé nativement par Rollup/Vite sur les modules ES (`"type": "module"`).
  - **Code Splitting :** Comportement par défaut de Vite/Rollup (aucun découpage `manualChunks` personnalisé dans `vite.config.ts`) ; le Web Worker `worldSimulationWorker.ts` est automatiquement compilé dans un chunk séparé.
  - **Lazy Loading d'assets :** Implémenté au niveau applicatif (Stage 1 / Stage 2 pour l'overworld + chargement à la demande `ensureDungeonAssetsLoaded(zoneId)` par donjon + streaming de pistes audio `.ogg`).
- **Compatibilité navigateur :** Navigateurs modernes supportant **ES2022**, **WebGL 2** (avec repli WebGL 1), **Web Audio API** et **Web Workers ES Modules**. Responsive desktop et mobile (`viewport-fit=cover`, contrôles tactiles virtuels et souris/clavier).
- **PWA / Service Worker :** **Absent** (aucun `manifest.webmanifest` ni Service Worker enregistré).

---

## 13. Tests et performances mesurées

### 13.1 Suite de tests automatisés (`npx vitest run`)

Exécution réelle de la commande `npx vitest run` sur l'état actuel du dépôt :

- **Fichiers de test exécutés :** **29 suites de tests** (`tests/*.test.ts`).
- **Nombre total de tests :** **248 tests** (**248 réussis**, **0 échec**).
- **Durée totale d'exécution :** **`17,11 s`** (transformation : `3,81 s`, collecte : `12,51 s`, exécution cumulée des tests : `21,43 s`).

### 13.2 Métriques quantitatives mesurées (Tests d'intégration et Benchmarks)

*Conditions de mesure : Exécution automatisée via Vitest `3.2.7` sous Node.js sur la scène Three.js réelle (`WorldRenderer`, `EntityRenderer`, `TextureRegistry`, `ShipPhysics`, `ShorelineNavigation`, `FloatingTextManager`).*

| Métrique | Valeur mesurée | Conditions de mesure / Source |
| :--- | :--- | :--- |
| **Nombre total d'objets `Mesh` / `InstancedMesh` dans l'Overworld complet** | **`<= 125` maillages** (réduit depuis `502` avant consolidation par instancing) | Mesuré dans `tests/performanceOptimization.test.ts` après construction intégrale de tous les chunks des 8 îles (`flushAllPendingChunks`). |
| **Nombre d'objets `Mesh` / `InstancedMesh` visibles après culling de chunks** | **`<= 110` maillages visibles** (réduit depuis `497`) | Mesuré dans `tests/performanceOptimization.test.ts` après un appel à `worldRenderer.update(state, 0.016, player.x, player.z)`. |
| **Benchmark physique maritime + SDF côtier 8 îles (`10 000` frames)** | **`~846 ms` pour 10 000 ticks** (soit **`~0,085 ms / tick`**, budget max `< 1 500 ms`) | Mesuré dans `tests/maritimeRegressions.test.ts` (`10 000` pas consécutifs de simulation navale et de résolution de collision de coque à 11 points). |
| **Nombre de textures PNG HD préchargées au démarrage** | **`< 80` textures HD** | Mesuré dans `tests/performanceOptimization.test.ts` via `textureRegistry.loadAllHdAssets()` (exclusion des anciennes planches 2D remplacées par la 3D). |
| **Plafond de nœuds DOM du pool de textes flottants** | **`<= 45` nœuds DOM** | Mesuré dans `tests/performanceOptimization.test.ts` sous un stress-test de `120` apparitions simultanées de textes de dégâts. |
| **Draw calls de la faune mondiale (`WildlifeSystem`)** | **`5` `InstancedMesh` (5 draw calls)** | Capacité max : `126` agents (`36` oiseaux, `28` papillons, `32` lucioles, `22` animaux terrestres, `8` dauphins). |
| **Draw calls des effets météo (`WeatherVfxRenderer`)** | **`2` `InstancedMesh` (2 draw calls)** | `520` gouttes de pluie + `84` brumes d'embruns. |
| **Complexité géométrique de la cape Verlet (`CapeClothMesh`)** | **`143` sommets / `240` triangles (1 draw call)** | Grille `11 × 13` mise à jour avec `5` itérations de relaxation de contraintes par frame (`src/render/capePhysics.ts`). |
| **Draw calls des murs d'un donjon** | **`2` `Mesh` fusionnés (2 draw calls)** | `DungeonWallsSides` + `DungeonWallsTops` fusionnés via `mergeStaticGeometries` (`src/render/worldRenderer.ts`). |

### 13.3 Métriques runtime navigateur / GPU non mesurées hors navigateur matériel

Conformément à la règle d'exactitude factuelle (l'environnement de test courant étant un conteneur Linux Node.js sans écran ni GPU matériel), les métriques dépendant d'un GPU client en navigateur réel sont indiquées comme **Non mesuré** :

- **FPS moyens et FPS minimums (1% low / P99)** en navigateur matériel : **Non mesuré** *(instrumentation disponible à l'exécution via `window.__CAT_QUEST__.getMetrics().fps`)*.
- **Temps de frame moyen (ms), Temps CPU global par frame en navigateur et Temps GPU par frame** : **Non mesuré**.
- **Nombre total de draw calls WebGL (`renderer.info.render.calls`) et de triangles (`renderer.info.render.triangles`) sur une frame complète en navigateur** : **Non mesuré** *(dépend des `.glb` externes résolus par le GPU ; exposé à l'exécution via `window.__CAT_QUEST__.getMetrics().drawCalls` et `.triangles`)*.
- **Mémoire JS Heap et mémoire VRAM GPU en navigateur** : **Non mesuré** *(le compteur de géométries et textures GPU est exposé via `window.__CAT_QUEST__.getMetrics().geometries` et `.gpuTextures`)*.
- **Temps de chargement réseau initial en navigateur** : **Non mesuré**.

---

## 14. Documentation technique et dépendances

### 14.1 Dépendances et scripts de `/package.json`

- **Scripts NPM définis :**
  - `"dev": "vite"`
  - `"start": "vite"`
  - `"build": "tsc && vite build"`
  - `"preview": "vite preview"`
  - `"lint": "tsc --noEmit"`
  - `"test": "vitest run"`
- **Dépendances de production (`dependencies`) :**
  - `"three": "^0.174.0"`
- **Dépendances de développement (`devDependencies`) :**
  - `"@types/three": "^0.174.0"`
  - `"typescript": "~5.7.3"`
  - `"vite": "^6.2.0"`
  - `"vitest": "^3.0.8"`
- **Fichiers de verrouillage présents à la racine :** `package-lock.json` (NPM) et `bun.lock` (Bun).

### 14.2 Documentation technique présente dans le dépôt

| Fichier | Contenu factuel |
| :--- | :--- |
| `/README.md` | Présentation fonctionnelle du jeu, contrôles, liste des systèmes, commandes de développement et architecture des dossiers. |
| `/ASSET_INTEGRATION_MANIFEST.md` | Documentation du pipeline d'intégration des modèles 3D `.glb`, des sprites HD et des fichiers audio `.ogg`. |
| `/ASSET_PRODUCTION_MATRIX.md` | Matrice de correspondance entre les entités du jeu et leurs fichiers d'assets 2D/3D/Audio. |
| `/GRAPHIFY_ASSET_AUDIT.md` | Audit technique des modèles, textures et animations intégrés dans `public/assets/`. |
| `/MARITIME_OVERHAUL_REPORT.md` | Spécification technique du solveur naval 120 Hz, du SDF côtier multi-îles, de la coque orientée à 11 points et des shaders océaniques. |
| `/CREDITS.md` | Attributions et licences des assets graphiques, modèles 3D et pistes audio. |

### 14.3 Inventaire des 29 suites de tests (`/tests/*.test.ts`)

1. `tests/animationpipeline30fps.test.ts` (7 tests) — Pipeline d'animation 30 FPS et clips 8 directions.
2. `tests/artUpgrade.test.ts` (8 tests) — Registre de textures, découpage UV et surfaces PBR.
3. `tests/assetsAndMimic.test.ts` (7 tests) — Intégrité des assets 3D/HD et machine à états du Mimic.
4. `tests/audioEngine.test.ts` (7 tests) — Mixeur 4 bus, pool de voix polyphoniques et préférences audio.
5. `tests/audioSfxManifest.test.ts` (7 tests) — Validation des 107 groupes SFX et de l'existence des 237 fichiers `.ogg`.
6. `tests/cameraViewport.test.ts` (4 tests) — Caméra diorama, FOV adaptatif et conversion NDC -> Monde.
7. `tests/capePhysics.test.ts` (7 tests) — Solveur Verlet 11×13, contraintes, collision dorsale et profils de capes.
8. `tests/combat.test.ts` (11 tests) — Dégâts, critiques, combos, esquives, lancement des 7 sorts et effets de statut.
9. `tests/dioramaLightingAndVfx.test.ts` (6 tests) — Éclairage local à 12 lampes, masques superelliptiques héros et flipbooks VFX.
10. `tests/dungeon3dImmerse.test.ts` (5 tests) — Génération 3D des 6 donjons, murs fusionnés, torches et pièges.
11. `tests/enemyAI.test.ts` (9 tests) — FSM des ennemis, télégraphes, projectiles, zones de danger et phases de boss.
12. `tests/entity3dOverhaul.test.ts` (12 tests) — Rendu 3D des entités, rigs procéduraux (Loup, Slime, Mai) et `ModelRegistry`.
13. `tests/equipmentRig.test.ts` (9 tests) — Squelette 2D à 15 os du héros et calibration des 27 équipements.
14. `tests/gameEngine.test.ts` (14 tests) — Boucle de simulation, collisions, transitions de zones, PNJ et compagnon.
15. `tests/graphicalOverhaul.test.ts` (6 tests) — Shaders d'eau, végétation instanciée, portails et post-processing.
16. `tests/heroDirection.test.ts` (9 tests) — Hystérésis directionnelle 8 voies et priorités d'états d'animation.
17. `tests/maritimeOverhaul.test.ts` (12 tests) — Embarquement/débarquement parabolique, navigation et accostage sur les 8 îles.
18. `tests/maritimeRegressions.test.ts` (14 tests) — Anti-tunneling naval, glissement côtier SDF et benchmark 10 000 ticks.
19. `tests/modelRegistryCatalog.test.ts` (7 tests) — Validation du catalogue de 52 modèles `.glb`, manifeste externe et auto-LOD.
20. `tests/overhaul3dAndCampaign.test.ts` (12 tests) — Campagne complète, 6 donjons, 8 îles et pureté architecturale de `src/game/`.
21. `tests/performanceOptimization.test.ts` (5 tests) — Consolidation des `InstancedMesh`, culling de chunks, cache overworld et pool DOM.
22. `tests/progression.test.ts` (6 tests) — Courbes d'XP, montée de niveau, statistiques d'équipement et forge.
23. `tests/quests.test.ts` (6 tests) — Progression des quêtes principales et secondaires et récompenses.
24. `tests/saveSystem.test.ts` (7 tests) — Sauvegarde/chargement `localStorage`, migration et tolérance aux pannes.
25. `tests/shipPhysics.test.ts` (15 tests) — Cinématique navale 120 Hz, freinage, marche arrière et hydrodynamique.
26. `tests/shorelineNavigation.test.ts` (14 tests) — Exactitude mathématique du SDF côtier Newton et de la coque à 11 points.
27. `tests/spatialHash.test.ts` (5 tests) — Insertion, suppression et requêtes radiales de `SpatialHashGrid`.
28. `tests/weatherAndOptions.test.ts` (9 tests) — Machine météo déterministe, impact gameplay/audio et presets graphiques.
29. `tests/wildlifeAndAtmosphere.test.ts` (8 tests) — Simulation des 5 espèces de faune instanciées et respect du SDF côtier.
