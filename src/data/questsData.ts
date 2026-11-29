import type { DialogueLine, QuestDefinition, QuestId } from '../game/types';

export const QUESTS: Record<QuestId, QuestDefinition> = {
  main_dragon_blood: {
    id: 'main_dragon_blood',
    title: "L'Éveil du Sang-de-Dragon",
    isMain: true,
    recommendedLevel: 1,
    summary:
      'Drak-Miaou le Dragon-Griffe sème la terreur depuis les Monts Prr-Glacés. Réveillez votre héritage félin et sauvez Félingard !',
    steps: [
      {
        id: 'main_act_1',
        title: 'Acte 1 — Audiences à Miaou-bourg',
        description: 'Parler au Maire Moustache au sud de la place de Miaou-bourg.',
        objectiveType: 'talk_npc',
        targetId: 'mayor_moustache',
        requiredCount: 1,
        targetZoneId: 'overworld',
        targetPos: { x: -2, z: 26 },
        stepReward: { xp: 40, gold: 60 },
      },
      {
        id: 'main_act_2',
        title: 'Acte 2 — La Clé de la Grotte',
        description:
          'Explorer la Grotte des Souris-Fantômes (Est des Plaines, Niv. 2), vaincre le Roi Rat-Spectre et récupérer la Clé Runique.',
        objectiveType: 'defeat_boss',
        targetId: 'boss_rat_king',
        requiredCount: 1,
        targetZoneId: 'dungeon_ghost_cave',
        targetPos: { x: 0, z: -18 },
        overworldPortalPos: { x: 30, z: 4 },
        stepReward: { xp: 150, gold: 150, itemId: 'sword_steel' },
        onCompleteDialogue: [
          {
            speaker: 'Miaou-sprit',
            portraitId: 'miaou_sprit',
            text: "Purr-fait ! Le Roi Rat-Spectre est renvoyé dans son fromage spectral ! N'oublie pas d'ouvrir le Coffre Doré pour prendre la Clé Runique !",
          },
          {
            speaker: 'Miaou-sprit',
            portraitId: 'miaou_sprit',
            text: "Cap au Nord vers les Monts Prr-Glacés ! L'Antre du Dragon-Griffe nous attend — pense à forger un peu d'équipement chez Kit-Chat avant d'y aller !",
          },
        ],
      },
      {
        id: 'main_act_3',
        title: 'Acte 3 — Le Dragon-Griffe',
        description:
          "Traverser les Monts Prr-Glacés, ouvrir l'Antre du Dragon-Griffe (Nord, Niv. 5) et vaincre Drak-Miaou.",
        objectiveType: 'defeat_boss',
        targetId: 'boss_dragon_claw',
        requiredCount: 1,
        targetZoneId: 'dungeon_dragon_lair',
        targetPos: { x: 0, z: -11 },
        overworldPortalPos: { x: 8, z: -42 },
      },
    ],
    completionReward: {
      xp: 400,
      gold: 500,
      itemId: 'blade_dragon',
    },
  },

  side_yarn_hunt: {
    id: 'side_yarn_hunt',
    title: 'Chasse aux Pelotes',
    isMain: false,
    recommendedLevel: 1,
    summary:
      'Des Slime-Pelotes bondissent partout dans les Plaines de Miaou-Vert et emmêlent les moustaches des villageois !',
    steps: [
      {
        id: 'yarn_hunt_kill',
        title: 'Démêler les Plaines',
        description: 'Vaincre 5 Slime-Pelotes dans les Plaines de Miaou-Vert.',
        objectiveType: 'kill_enemy',
        targetId: 'slime_yarn',
        requiredCount: 5,
        targetZoneId: 'overworld',
        targetPos: { x: 20, z: 24 },
      },
    ],
    completionReward: {
      xp: 110,
      gold: 140,
      itemId: 'helm_knight',
    },
    acceptDialogue: [
      {
        speaker: 'Miaou-sprit',
        portraitId: 'miaou_sprit',
        text: "Une chasse aux Slime-Pelotes ! Facile comme attraper un point lumineux ! En plus, la récompense est un vrai Heaume de Chat-valier !",
      },
    ],
  },

  side_lost_blade: {
    id: 'side_lost_blade',
    title: "L'Épée Perdue du Bois Griffu",
    isMain: false,
    recommendedLevel: 3,
    summary:
      'Un ancien chevalier félin a caché son trésor tout au fond du Bois Griffu, sous la garde féroce des Loups-Épines.',
    steps: [
      {
        id: 'lost_blade_chest',
        title: 'Le Coffre du Bois Griffu',
        description:
          'Trouver et ouvrir le coffre ancien caché au nord-ouest du Bois Griffu.',
        objectiveType: 'open_chest',
        targetId: 'chest_forest_lost_blade',
        requiredCount: 1,
        targetZoneId: 'overworld',
        targetPos: { x: -38, z: -22 },
      },
    ],
    completionReward: {
      xp: 180,
      gold: 200,
      itemId: 'staff_arcane',
    },
    acceptDialogue: [
      {
        speaker: 'Miaou-sprit',
        portraitId: 'miaou_sprit',
        text: "Ouh, le Bois Griffu à l'Ouest donne la chair de poule... enfin, de chat ! Prépare tes esquives contre les Loups-Épines !",
      },
    ],
  },

  side_corsair_bounty: {
    id: 'side_corsair_bounty',
    title: 'Prime de la Côte des Corsaires',
    isMain: false,
    recommendedLevel: 4,
    summary:
      'Des Crabes-Corsaires pillent les épaves de la Côte des Corsaires au Sud-Est ! Embarque sur le Patte-au-Vent et nettoie la plage.',
    steps: [
      {
        id: 'corsair_crabs_kill',
        title: 'Nettoyer les Lagons',
        description: 'Vaincre 4 Crabes-Corsaires sur la Côte des Corsaires (Sud-Est).',
        objectiveType: 'kill_enemy',
        targetId: 'corsair_crab',
        requiredCount: 4,
        targetZoneId: 'overworld',
        targetPos: { x: 92, z: 48 },
      },
    ],
    completionReward: { xp: 240, gold: 220, itemId: 'claws_lynx' },
  },

  side_lighthouse_chest: {
    id: 'side_lighthouse_chest',
    title: 'Le Trésor du Capitaine Griffe-Noire',
    isMain: false,
    recommendedLevel: 5,
    summary:
      'Le redoutable Capitaine Griffe-Noire a amassé un butin fabuleux au fond de la Crique des Corsaires.',
    steps: [
      {
        id: 'corsair_captain_boss',
        title: 'Abordage en Crique',
        description: 'Entrer dans la Crique des Corsaires et vaincre le Capitaine Griffe-Noire.',
        objectiveType: 'defeat_boss',
        targetId: 'boss_corsair_captain',
        requiredCount: 1,
        targetZoneId: 'dungeon_corsair_cove',
        targetPos: { x: 0, z: -18 },
        overworldPortalPos: { x: 92, z: 36 },
      },
    ],
    completionReward: { xp: 340, gold: 320, itemId: 'spear_fishbone' },
  },

  side_swamp_toads: {
    id: 'side_swamp_toads',
    title: 'Coassements dans la Brume',
    isMain: false,
    recommendedLevel: 7,
    summary:
      'Les Crapauds-Brumeux empoisonnent les eaux du Marais des Moustaches Brumeuses au Sud-Ouest.',
    steps: [
      {
        id: 'swamp_toads_kill',
        title: 'Assainir le Marais',
        description: 'Vaincre 4 Crapauds-Brumeux dans le Marais des Moustaches Brumeuses.',
        objectiveType: 'kill_enemy',
        targetId: 'swamp_toad',
        requiredCount: 4,
        targetZoneId: 'overworld',
        targetPos: { x: -80, z: 60 },
      },
    ],
    completionReward: { xp: 420, gold: 350, itemId: 'staff_ember' },
  },

  side_sunken_relic: {
    id: 'side_sunken_relic',
    title: 'La Relique du Sanctuaire Englouti',
    isMain: false,
    recommendedLevel: 8,
    summary:
      "L'Hydre des Moustaches garde une relique arcanique dans les profondeurs du Sanctuaire Englouti.",
    steps: [
      {
        id: 'sunken_hydra_boss',
        title: 'Dompter l’Hydre',
        description: "Explorer le Sanctuaire Englouti (Marais, Niv. 8) et vaincre l'Hydre des Moustaches.",
        objectiveType: 'defeat_boss',
        targetId: 'boss_swamp_hydra',
        requiredCount: 1,
        targetZoneId: 'dungeon_sunken_sanctum',
        targetPos: { x: 0, z: -18 },
        overworldPortalPos: { x: -82, z: 49 },
      },
    ],
    completionReward: { xp: 520, gold: 440, itemId: 'armor_robe' },
  },

  side_dune_vipers: {
    id: 'side_dune_vipers',
    title: 'Venin sur les Dunes Dorées',
    isMain: false,
    recommendedLevel: 10,
    summary:
      'Des Vipères des Dunes harcèlent les caravanes près de l’Oasis du Sud.',
    steps: [
      {
        id: 'dune_vipers_kill',
        title: 'Sécuriser l’Oasis',
        description: 'Vaincre 4 Vipères des Dunes dans le Désert des Dunes Dorées (Sud).',
        objectiveType: 'kill_enemy',
        targetId: 'dune_viper',
        requiredCount: 4,
        targetZoneId: 'overworld',
        targetPos: { x: 6, z: 106 },
      },
    ],
    completionReward: { xp: 620, gold: 480, itemId: 'bow_hunter' },
  },

  side_oasis_treasure: {
    id: 'side_oasis_treasure',
    title: 'L’Énigme du Sphinx-Miaou',
    isMain: false,
    recommendedLevel: 11,
    summary:
      'Au sud des Dunes Dorées s’ouvre le Tombeau du Sphinx, gardé par un colosse de grès solaire.',
    steps: [
      {
        id: 'sand_sphinx_boss',
        title: 'Défier le Sphinx',
        description: 'Entrer dans le Tombeau du Sphinx (Désert, Niv. 11) et vaincre le Sphinx-Miaou.',
        objectiveType: 'defeat_boss',
        targetId: 'boss_sand_sphinx',
        requiredCount: 1,
        targetZoneId: 'dungeon_sphinx_tomb',
        targetPos: { x: 0, z: -18 },
        overworldPortalPos: { x: 6, z: 118 },
      },
    ],
    completionReward: { xp: 760, gold: 600, itemId: 'axe_battle' },
  },

  side_mountain_golems: {
    id: 'side_mountain_golems',
    title: 'Titans de Griffe-de-Roc',
    isMain: false,
    recommendedLevel: 13,
    summary:
      'Les Golems de Givre s’éveillent sur les Pics de Griffe-de-Roc au Nord-Est.',
    steps: [
      {
        id: 'mountain_golems_kill',
        title: 'Briser la Glace',
        description: 'Vaincre 4 Golems de Givre sur les Pics de Griffe-de-Roc ou les Monts Prr-Glacés.',
        objectiveType: 'kill_enemy',
        targetId: 'frost_golem',
        requiredCount: 4,
        targetZoneId: 'overworld',
        targetPos: { x: 75, z: -85 },
      },
    ],
    completionReward: { xp: 840, gold: 650, itemId: 'hammer_frost' },
  },

  side_frost_forges: {
    id: 'side_frost_forges',
    title: 'Le Maître de la Forge Glaciale',
    isMain: false,
    recommendedLevel: 15,
    summary:
      'Le Colosse de la Forge Glaciale protège les secrets des anciens forgerons félins de Griffe-de-Roc.',
    steps: [
      {
        id: 'frost_colossus_boss',
        title: 'Éteindre le Colosse',
        description: 'Entrer dans la Forge Glaciale (Griffe-de-Roc, Niv. 15) et vaincre le Colosse.',
        objectiveType: 'defeat_boss',
        targetId: 'boss_frost_colossus',
        requiredCount: 1,
        targetZoneId: 'dungeon_frost_forge',
        targetPos: { x: 0, z: -18 },
        overworldPortalPos: { x: 75, z: -97 },
      },
    ],
    completionReward: { xp: 1050, gold: 800, itemId: 'helm_dragon' },
  },

  side_obsidian_spiders: {
    id: 'side_obsidian_spiders',
    title: 'Toiles de Basalte',
    isMain: false,
    recommendedLevel: 16,
    summary:
      "Sur les Terres Volcaniques à l'Est, des Araignées d'Obsidienne bloquent les sentiers de la caldeira.",
    steps: [
      {
        id: 'obsidian_spiders_kill',
        title: 'Trancher les Toiles',
        description: "Vaincre 4 Araignées d'Obsidienne sur les Terres Volcaniques (Est).",
        objectiveType: 'kill_enemy',
        targetId: 'obsidian_spider',
        requiredCount: 4,
        targetZoneId: 'overworld',
        targetPos: { x: 112, z: -20 },
      },
    ],
    completionReward: { xp: 1150, gold: 880, itemId: 'armor_dragon' },
  },

  side_volcanic_vanguard: {
    id: 'side_volcanic_vanguard',
    title: 'Avant-Garde de Drak-Miaou',
    isMain: false,
    recommendedLevel: 18,
    summary:
      'Les Chevaliers de Lave montent la garde autour de la caldeira volcanique. Écrasez l’élite de Drak-Miaou !',
    steps: [
      {
        id: 'lava_knights_kill',
        title: 'Vaincre les Chevaliers de Lave',
        description: 'Vaincre 3 Chevaliers de Lave sur les Terres Volcaniques de Drak-Miaou.',
        objectiveType: 'kill_enemy',
        targetId: 'lava_knight',
        requiredCount: 3,
        targetZoneId: 'overworld',
        targetPos: { x: 112, z: -20 },
      },
    ],
    completionReward: { xp: 1450, gold: 1100, itemId: 'blade_dragon' },
  },
};

export const QUEST_LIST: QuestDefinition[] = [
  QUESTS.main_dragon_blood,
  QUESTS.side_yarn_hunt,
  QUESTS.side_lost_blade,
  QUESTS.side_corsair_bounty,
  QUESTS.side_lighthouse_chest,
  QUESTS.side_swamp_toads,
  QUESTS.side_sunken_relic,
  QUESTS.side_dune_vipers,
  QUESTS.side_oasis_treasure,
  QUESTS.side_mountain_golems,
  QUESTS.side_frost_forges,
  QUESTS.side_obsidian_spiders,
  QUESTS.side_volcanic_vanguard,
];

export function getQuestDefinition(id: QuestId): QuestDefinition {
  return QUESTS[id];
}

// ============================================================================
// Dialogues VF pleins d'humour félin
// ============================================================================

export const INTRO_DIALOGUE: DialogueLine[] = [
  {
    speaker: 'Miaou-sprit',
    portraitId: 'miaou_sprit',
    text: "Miaou-jour, jeune Chat-valier ! Je suis Miaou-sprit, ton guide astral garanti sans boules de poils !",
  },
  {
    speaker: 'Miaou-sprit',
    portraitId: 'miaou_sprit',
    text: "Félingard est en grand danger : suis ma flèche dorée et va vite parler au Maire Moustache juste à côté de nous !",
  },
];

export const MAYOR_DIALOGUES: Record<
  'act1' | 'act2' | 'act3' | 'postVictory',
  DialogueLine[]
> = {
  act1: [
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "Ah, enfin un aventurier aux griffes affûtées ! Par mes moustaches, c'est une véritable chat-astrophe !",
    },
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "Drak-Miaou, le terrible Dragon-Griffe, s'est réveillé dans les Monts Prr-Glacés au Nord et a scellé son antre d'une barrière runique !",
    },
    {
      speaker: 'Miaou-sprit',
      portraitId: 'miaou_sprit',
      text: "Oh ! Le Sang-de-Dragon coule dans tes veines, héros ! Mais sans la Clé Runique, cette barrière ne nous laissera même pas passer une vibrisse.",
    },
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "Exactement ! Le Roi Rat-Spectre a volé la Clé Runique dans la Grotte des Souris-Fantômes, à l'Est des Plaines. Prends ces pièces, consulte le Panneau de Quêtes, et bonne chasse !",
    },
  ],
  act2: [
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "La Grotte des Souris-Fantômes se trouve à l'Est des Plaines de Miaou-Vert. Pense à frapper au corps-à-corps pour recharger ton mana, et fais une sieste à l'Auberge si besoin !",
    },
  ],
  act3: [
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "Incroyable, tu as vaincu le Roi Rat-Spectre ! Avec la Clé Runique en patte, tu peux maintenant forcer l'Antre du Dragon-Griffe dans les Monts Prr-Glacés au Nord !",
    },
    {
      speaker: 'Miaou-sprit',
      portraitId: 'miaou_sprit',
      text: "Un petit détour par la Forge de Kit-Chat pour améliorer tes sorts ne fera pas de mal avant d'affronter Drak-Miaou !",
    },
  ],
  postVictory: [
    {
      speaker: 'Maire Moustache',
      portraitId: 'mayor_moustache',
      text: "Gloire à toi, Légende de Félingard ! Grâce à ton courage, nos siestes au soleil sont de nouveau purr-faitement paisibles !",
    },
  ],
};

export const SEALED_DRAGON_LAIR_DIALOGUE: DialogueLine[] = [
  {
    speaker: 'Miaou-sprit',
    portraitId: 'miaou_sprit',
    text: "Halte-là, moustache brûlée ! Une barrière runique scelle l'Antre du Dragon-Griffe !",
  },
  {
    speaker: 'Miaou-sprit',
    portraitId: 'miaou_sprit',
    text: "Il nous faut la Clé Runique ! Direction la Grotte des Souris-Fantômes à l'Est des Plaines de Miaou-Vert (Niv. 2) pour la reprendre au Roi Rat-Spectre !",
  },
];

export const BOSS_DRAGON_PHASE2_DIALOGUE: DialogueLine[] = [
  {
    speaker: 'Drak-Miaou, Dragon-Griffe',
    portraitId: 'boss_dragon_claw',
    text: 'Grr-miaou ! Tu oses ébouriffer mes écailles ?! Goûte à ma fureur draconique !',
  },
];

export const VICTORY_DIALOGUE: DialogueLine[] = [
  {
    speaker: 'Drak-Miaou, Dragon-Griffe',
    portraitId: 'boss_dragon_claw',
    text: 'Miaaaou... Mes écailles... Vaincu par un si petit chat-valier... Tu mérites vraiment le titre de Sang-de-Dragon...',
  },
  {
    speaker: 'Miaou-sprit',
    portraitId: 'miaou_sprit',
    text: 'HOURRA-MIAOU !! Drak-Miaou est vaincu et Félingard est sauvé ! Tu entres officiellement dans Les Chroniques de Félingard !',
  },
];

export const INN_REST_MESSAGE =
  'Zzz... Ronron... Miaou ! PV & PM restaurés à 100 % et partie sauvegardée !';
