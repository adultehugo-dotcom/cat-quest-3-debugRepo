# Les Chroniques de Félingard — Édition Native (Godot 4 .NET + C#)

## Jouer en 1 clic (Windows — sans rien installer)

Double-cliquez simplement sur **`Jouer-Felingard.bat`** à la racine du dossier :

- **Premier lancement (ou après une mise à jour par une IA)** : le script télécharge une seule fois les outils portables (.NET 8 + moteur Godot 4.4.1) dans `%LOCALAPPDATA%\FelingardToolchain`, synchronise les assets, génère l'application autonome `native\build\LesChroniquesDeFelingard.exe` et lance le jeu automatiquement.
- **Lancements suivants** : si aucun fichier n'a changé, `LesChroniquesDeFelingard.exe` démarre immédiatement comme une application Windows normale.
- **Alternative sans compilation locale** : l'onglet **Actions** de GitHub (workflow *Build Native Windows App*) compile automatiquement et fournit un fichier `LesChroniquesDeFelingard-Windows-x64.zip` prêt à jouer.

## Architecture conçue pour les mises à jour par IA

1. **`native/Felingard.Core/`** — Simulation 100 % C# pur (.NET 8, zéro dépendance moteur) : physique navire 120 Hz, navigation côtière 8 îles, combat, 7 sorts, statuts, IA ennemis/boss, quêtes, forge, progression, sauvegarde JSON.
2. **`native/Felingard.Tests/`** — Suite de tests xUnit (`dotnet test native/Felingard.Tests/Felingard.Tests.csproj`) exécutable en 1 seconde sans interface graphique.
3. **`native/Felingard.Godot/`** — Projet Godot 4.4.1 (.NET) **100 % Code-First** (une seule scène racine `scenes/Main.tscn`, tout le rendu 3D/2.5D, les 5 shaders `.gdshader`, l'audio et l'UI sont en texte clair C# et JSON).
4. **`native/Felingard.Godot/data/*.json`** — Toutes les données du jeu (îles, donjons, ennemis, équipements, sorts, quêtes, bestiaire, audio). Pour ré-exporter depuis les fichiers TypeScript d'origine : `npx vite-node scripts/export-native-data.ts`.
