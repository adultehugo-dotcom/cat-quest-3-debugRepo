# Les Chroniques de Félingard — Édition Native Windows (C# / Godot 4)

Action-RPG 3D stylisé inspiré de *Cat Quest*, compilé en application Windows autonome (`.exe`).

## Jouer en un clic (Windows)

Double-cliquez simplement sur **`Jouer-Felingard.bat`**.

- **Premier lancement** : télécharge automatiquement une version portable du SDK `.NET 8`, de `Godot 4.4.1 (.NET)` et des modèles d'export Windows dans `%LOCALAPPDATA%\FelingardToolchain` (aucune installation système requise), puis génère `native/build/LesChroniquesDeFelingard.exe` et lance le jeu.
- **Lancements suivants** : si aucun fichier n'a été modifié, le jeu démarre instantanément. Après une mise à jour du code ou des assets, la reconstruction incrémentale se fait automatiquement en quelques secondes avant le lancement.

## Architecture du dépôt

- `Jouer-Felingard.bat` — Lanceur Windows 1-clic.
- `scripts/build-and-play.ps1` — Pipeline autonome de compilation, import et export Windows.
- `native/Felingard.Core/` — Simulation pure C# (monde, 8 îles, navigation maritime, combats, 7 sorts, 17 ennemis/boss, quêtes, forge, sauvegarde).
- `native/Felingard.Godot/` — Rendu 3D natif OpenGL 3.3 (`gl_compatibility`), shaders PBR terrain & océan, météo & cycle jour/nuit, faune vivante, VFX flipbook, audio OGG/WAV, et interface parchemin & or.
- `native/Felingard.Tests/` — Tests unitaires de `Felingard.Core`.
