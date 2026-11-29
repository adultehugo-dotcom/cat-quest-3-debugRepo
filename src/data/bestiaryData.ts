// ============================================================================
// Catalogue du Bestiaire — Les Chroniques de Félingard (Phase 6)
// Réutilise exclusivement les portraits existants (./assets/characters/*.png).
// Zéro import Three.js, zéro référence au DOM.
// ============================================================================

import { ENEMIES } from './enemiesData';
import type {
  EnemyMaterialSound,
  EnemyTypeId,
  StatusEffectId,
} from '../game/types';

export interface BestiarySkillSummary {
  id: string;
  name: string;
  summary: string;
  elementLabel: string;
}

export interface BestiaryEntryMetadata {
  typeId: EnemyTypeId;
  portraitPath: string;
  zoneLabel: string;
  lockedZoneHint: string;
  materialSound: EnemyMaterialSound;
  materialLabel: string;
  sensitivities: string[];
  resistances: string[];
  statusInflicted: StatusEffectId[];
  statusVulnerabilities: StatusEffectId[];
  statusImmunities: StatusEffectId[];
  skills: BestiarySkillSummary[];
  lore: string;
}

export const BESTIARY_ORDER: readonly EnemyTypeId[] = [
  'slime_yarn',
  'mouse_goblin',
  'thorn_wolf',
  'fishbone_skeleton',
  'corsair_crab',
  'frost_golem',
  'swamp_toad',
  'dune_viper',
  'obsidian_spider',
  'lava_knight',
  'mimic',
  'boss_rat_king',
  'boss_corsair_captain',
  'boss_swamp_hydra',
  'boss_sand_sphinx',
  'boss_frost_colossus',
  'boss_dragon_claw',
];

export const ENEMY_MATERIAL_LABELS: Readonly<Record<EnemyMaterialSound, string>> = {
  gelatinous: 'Gélatineux',
  flesh_fur: 'Chair & Fourrure',
  bone: 'Ossements',
  stone_ice: 'Pierre & Glace',
  spectral: 'Spectral',
  dragon_scales: 'Écailles draconiques',
};

export const STATUS_DISPLAY_LABELS: Readonly<Record<StatusEffectId, string>> = {
  burn: 'Brûlure',
  chill: 'Givre',
  poison: 'Poison',
  bleed: 'Saignement',
  stun: 'Étourdissement',
  shock: 'Choc',
  curse: 'Malédiction',
};

const ELEMENT_LABELS: Readonly<Record<string, string>> = {
  physical: 'Physique',
  fire: 'Feu',
  frost: 'Givre',
  poison: 'Poison',
  spectral: 'Spectral',
};

function describePattern(typeId: EnemyTypeId, patternId: string): string {
  switch (`${typeId}:${patternId}`) {
    case 'slime_yarn:yarn_bounce':
      return 'Bond écrasant laissant une flaque collante qui ralentit.';
    case 'slime_yarn:slime_gel_burst':
      return 'Éclaboussure toxique ciblée pouvant empoisonner.';
    case 'mouse_goblin:dagger_cone':
      return 'Entaille rapide en éventail à courte portée.';
    case 'mouse_goblin:goblin_poison_throw':
      return 'Lancer de dague empoisonnée en ligne droite.';
    case 'thorn_wolf:thorn_lunge':
      return 'Ruée féroce laissant un sillage de ronces tranchantes.';
    case 'thorn_wolf:wolf_thorn_burst':
      return 'Explosion de ronces autour du loup infligeant Saignement.';
    case 'fishbone_skeleton:bone_slash':
      return 'Large coup d’arête tranchante en cône frontal.';
    case 'fishbone_skeleton:bone_throw':
      return 'Arête spectrale lancée en boomerang aller-retour.';
    case 'frost_golem:seismic_slam':
      return 'Frappe lourde ébranlant le sol autour du colosse.';
    case 'frost_golem:frost_ring':
      return 'Anneau glacial périphérique glaçant les imprudents.';
    case 'frost_golem:golem_ice_spikes':
      return 'Série de trois pics de glace surgissant vers sa proie.';
    case 'boss_rat_king:rat_cheese_roll':
      return 'Lance deux meules roulantes à travers l’arène.';
    case 'boss_rat_king:rat_toxic_debris':
      return 'Pluie de détritus toxiques créant des flaques de miasme.';
    case 'boss_rat_king:rat_homing_orbs':
      return 'Orbes spectraux à tête chercheuse pouvant maudire.';
    case 'boss_rat_king:rat_spectral_scythe':
      return 'Onde tranchante en faux spectrale à longue portée.';
    case 'boss_rat_king:rat_abyssal_fissure':
      return 'Fissure d’énergie noire persistant au sol.';
    case 'boss_rat_king:rat_king_charge':
      return 'Charge spectrale fulgurante en ligne droite.';
    case 'boss_rat_king:rat_gnaw_cone':
      return 'Morsure royale rapide au corps-à-corps.';
    case 'boss_rat_king:rat_miasma_ring':
      return 'Anneau maudit rayonnant autour du trône.';
    case 'boss_dragon_claw:dragon_breath':
      return 'Balayage de flammes brûlantes en large cône.';
    case 'boss_dragon_claw:dragon_swoop_crash':
      return 'Piqué aérien écrasant la position du héros.';
    case 'boss_dragon_claw:dragon_meteors':
      return 'Pluie de météores laissant des cratères ardents.';
    case 'boss_dragon_claw:dragon_charge':
      return 'Charge incandescente traversant toute l’arène.';
    case 'boss_dragon_claw:dragon_seismic_ring':
      return 'Onde thermique annulaire (Phase 2) qui embrase le sol.';
    case 'boss_dragon_claw:dragon_inferno_claw':
      return 'Coup de griffe de braise en arc large (Phase 2).';
    case 'boss_dragon_claw:dragon_inferno_cross':
      return 'Croix infernale ardente scindant l’arène (Phase 2).';
    case 'corsair_crab:crab_pincer_cone':
      return 'Claquement de pinces acérées en éventail infligeant Saignement.';
    case 'corsair_crab:crab_shell_rush':
      return 'Charge blindée en ligne droite sur le sable.';
    case 'swamp_toad:toad_venom_lob':
      return 'Crachat toxique ciblé laissant une mare de miasmes ralentissante.';
    case 'swamp_toad:toad_belly_slam':
      return 'Écrasement massif projetant des éclaboussures acides.';
    case 'dune_viper:viper_fang_lunge':
      return 'Ruée sinueuse fulgurante aux crocs venimeux.';
    case 'dune_viper:viper_venom_spit':
      return 'Double jet de venin solaire à moyenne distance.';
    case 'obsidian_spider:spider_ember_web':
      return 'Toile incandescente qui brûle et ralentit les intrus.';
    case 'obsidian_spider:spider_obsidian_bite':
      return 'Morsure d’obsidienne tranchante provoquant un Saignement.';
    case 'lava_knight:lava_cleave':
      return 'Large coup de fendoir magmatique enflammant l’air.';
    case 'lava_knight:lava_fissure_line':
      return 'Ouvre une faille de lave persistante droit devant lui.';
    case 'boss_corsair_captain:corsair_sabre_arc':
      return 'Large balayage de sabre d’abordage provoquant un Saignement.';
    case 'boss_corsair_captain:corsair_cannon_barrage':
      return 'Salve de trois boulets explosifs sur la position du héros.';
    case 'boss_corsair_captain:corsair_boarding_rush':
      return 'Charge furieuse traversant la crique des corsaires.';
    case 'boss_swamp_hydra:hydra_mire_burst':
      return 'Pluie de quatre sphères de miasme empoisonnant le sol.';
    case 'boss_swamp_hydra:hydra_toxic_ring':
      return 'Vague toxique annulaire submergeant le sanctuaire.';
    case 'boss_swamp_hydra:hydra_fang_orb':
      return 'Trois orbes venimeux à tête chercheuse.';
    case 'boss_sand_sphinx:sphinx_solar_ray':
      return 'Faisceau solaire brûlant traçant une cicatrice ardente au sol.';
    case 'boss_sand_sphinx:sphinx_sandstorm_ring':
      return 'Anneau de tempête de sable incandescente autour du gardien.';
    case 'boss_sand_sphinx:sphinx_pounce':
      return 'Bond écrasant sur la position du héros.';
    case 'boss_frost_colossus:colossus_glacier_slam':
      return 'Frappe monumentale glaçant tout le secteur proche.';
    case 'boss_frost_colossus:colossus_spike_wave':
      return 'Déferlante de quatre stalagmites de glace en ligne.';
    case 'boss_frost_colossus:colossus_blizzard_ring':
      return 'Couronne de blizzard périphérique figeant les aventuriers.';
    case 'mimic:mimic_bite_cone':
      return 'Claquement de mâchoires acérées infligeant Saignement.';
    case 'mimic:mimic_ambush_lunge':
      return 'Bond vorace en ligne droite pour happer sa proie.';
    default:
      return 'Attaque télégraphiée redoutable.';
  }
}

function buildSkills(typeId: EnemyTypeId): BestiarySkillSummary[] {
  const def = ENEMIES[typeId];
  return def.patterns.map((pat) => ({
    id: pat.id,
    name: pat.name,
    summary: describePattern(typeId, pat.id),
    elementLabel: ELEMENT_LABELS[pat.element ?? 'physical'] ?? 'Physique',
  }));
}

function collectInflictedStatuses(typeId: EnemyTypeId): StatusEffectId[] {
  const def = ENEMIES[typeId];
  const seen = new Set<StatusEffectId>();
  for (const pat of def.patterns) {
    if (pat.statusProc) {
      seen.add(pat.statusProc.statusId);
    }
  }
  return Array.from(seen);
}

export const BESTIARY_ENTRIES: Readonly<Record<EnemyTypeId, BestiaryEntryMetadata>> = {
  slime_yarn: {
    typeId: 'slime_yarn',
    portraitPath: './assets/characters/slime_yarn.png',
    zoneLabel: 'Plaines d’Émeraude',
    lockedZoneHint: 'Aperçu près des Plaines d’Émeraude autour de Patte-Ville',
    materialSound: ENEMIES.slime_yarn.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.slime_yarn.materialSound],
    sensitivities: ['Feu (Flamme-ronron)', 'Lames tranchantes'],
    resistances: ['Chocs contondants'],
    statusInflicted: collectInflictedStatuses('slime_yarn'),
    statusVulnerabilities: ['burn', 'shock'],
    statusImmunities: ['bleed'],
    skills: buildSkills('slime_yarn'),
    lore: 'Une pelote gélatineuse bondissante qui laisse des traces poisseuses sur les sentiers verdoyants.',
  },
  mouse_goblin: {
    typeId: 'mouse_goblin',
    portraitPath: './assets/characters/mouse_goblin.png',
    zoneLabel: 'Plaines & Orée des Bois',
    lockedZoneHint: 'Rôde entre les Plaines d’Émeraude et la Forêt de Moustache',
    materialSound: ENEMIES.mouse_goblin.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.mouse_goblin.materialSound],
    sensitivities: ['Givre', 'Frappes rapides'],
    resistances: ['Poison léger'],
    statusInflicted: collectInflictedStatuses('mouse_goblin'),
    statusVulnerabilities: ['bleed', 'stun'],
    statusImmunities: [],
    skills: buildSkills('mouse_goblin'),
    lore: 'Pillard agile armé de dagues enduites de venin, prompt à harceler les voyageurs isolés.',
  },
  thorn_wolf: {
    typeId: 'thorn_wolf',
    portraitPath: './assets/characters/thorn_wolf.png',
    zoneLabel: 'Forêt de Moustache',
    lockedZoneHint: 'Chasse dans les clairières sombres de la Forêt de Moustache',
    materialSound: ENEMIES.thorn_wolf.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.thorn_wolf.materialSound],
    sensitivities: ['Feu', 'Foudre (Éclair-miaou)'],
    resistances: ['Saignement léger'],
    statusInflicted: collectInflictedStatuses('thorn_wolf'),
    statusVulnerabilities: ['burn', 'chill'],
    statusImmunities: [],
    skills: buildSkills('thorn_wolf'),
    lore: 'Prédateur couvert d’épines sylvestres capable de déclencher des salves de ronces acérées.',
  },
  fishbone_skeleton: {
    typeId: 'fishbone_skeleton',
    portraitPath: './assets/characters/fishbone_skeleton.png',
    zoneLabel: 'Grotte Fantôme & Terres Sauvages',
    lockedZoneHint: 'Hante la Grotte Fantôme et les ruines côtières',
    materialSound: ENEMIES.fishbone_skeleton.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.fishbone_skeleton.materialSound],
    sensitivities: ['Marteaux & Haches', 'Magie arcanique'],
    resistances: ['Armes perforantes'],
    statusInflicted: collectInflictedStatuses('fishbone_skeleton'),
    statusVulnerabilities: ['stun', 'shock'],
    statusImmunities: ['poison', 'bleed'],
    skills: buildSkills('fishbone_skeleton'),
    lore: 'Ancien matelot félin relevé par la magie spectrale, maniant des arêtes boomerang redoutables.',
  },
  frost_golem: {
    typeId: 'frost_golem',
    portraitPath: './assets/characters/frost_golem.png',
    zoneLabel: 'Toundra de Givrepattes',
    lockedZoneHint: 'Veille sur les étendues gelées de la Toundra de Givrepattes',
    materialSound: ENEMIES.frost_golem.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.frost_golem.materialSound],
    sensitivities: ['Feu', 'Brise-posture lourd (Hache / Marteau)'],
    resistances: ['Givre', 'Attaques légères'],
    statusInflicted: collectInflictedStatuses('frost_golem'),
    statusVulnerabilities: ['burn', 'shock'],
    statusImmunities: ['chill', 'bleed', 'poison'],
    skills: buildSkills('frost_golem'),
    lore: 'Colosse taillé dans la glace ancienne dont chaque pas fait trembler les sommets enneigés.',
  },
  boss_rat_king: {
    typeId: 'boss_rat_king',
    portraitPath: './assets/characters/boss_rat_king.png',
    zoneLabel: 'Donjon — Grotte Fantôme',
    lockedZoneHint: 'Règne au fond de la Grotte Fantôme (Donjon Niv. 3)',
    materialSound: ENEMIES.boss_rat_king.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_rat_king.materialSound],
    sensitivities: ['Foudre', 'Esquive parfaite + contre-attaque'],
    resistances: ['Malédiction', 'Poison'],
    statusInflicted: collectInflictedStatuses('boss_rat_king'),
    statusVulnerabilities: ['shock', 'burn'],
    statusImmunities: ['curse'],
    skills: buildSkills('boss_rat_king'),
    lore: 'Souverain spectral des rongeurs maudits, gardien de la Clé Runique au cœur des catacombes.',
  },
  boss_dragon_claw: {
    typeId: 'boss_dragon_claw',
    portraitPath: './assets/characters/boss_dragon_claw.png',
    zoneLabel: 'Donjon — Antre de Dragon-Griffe',
    lockedZoneHint: 'Dort dans l’Antre de Dragon-Griffe (Clé Runique requise)',
    materialSound: ENEMIES.boss_dragon_claw.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_dragon_claw.materialSound],
    sensitivities: ['Givre (Patte-givrée)', 'Foudre', 'Brise-posture'],
    resistances: ['Feu', 'Étourdissement court'],
    statusInflicted: collectInflictedStatuses('boss_dragon_claw'),
    statusVulnerabilities: ['chill', 'shock'],
    statusImmunities: ['burn'],
    skills: buildSkills('boss_dragon_claw'),
    lore: 'Le légendaire Dragon-Griffe, fléau de Félingard, dont la fureur embrase son antre en Phase 2.',
  },
  corsair_crab: {
    typeId: 'corsair_crab',
    portraitPath: './assets/characters/slime_yarn.png',
    zoneLabel: 'Côte des Corsaires & Lagons',
    lockedZoneHint: 'Patrouille sur les plages dorées de la Côte des Corsaires',
    materialSound: ENEMIES.corsair_crab.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.corsair_crab.materialSound],
    sensitivities: ['Foudre (Éclair-miaou)', 'Marteaux'],
    resistances: ['Attaques légères'],
    statusInflicted: collectInflictedStatuses('corsair_crab'),
    statusVulnerabilities: ['shock', 'stun'],
    statusImmunities: [],
    skills: buildSkills('corsair_crab'),
    lore: 'Crustacé cuirassé qui récupère les trésors d’épaves et pince les explorateurs téméraires.',
  },
  swamp_toad: {
    typeId: 'swamp_toad',
    portraitPath: './assets/characters/mouse_goblin.png',
    zoneLabel: 'Marais des Moustaches Brumeuses',
    lockedZoneHint: 'Coasse dans les brumes épaisses du Sanctuaire des Ronrons Oubliés',
    materialSound: ENEMIES.swamp_toad.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.swamp_toad.materialSound],
    sensitivities: ['Feu', 'Foudre'],
    resistances: ['Poison'],
    statusInflicted: collectInflictedStatuses('swamp_toad'),
    statusVulnerabilities: ['burn', 'shock'],
    statusImmunities: ['poison'],
    skills: buildSkills('swamp_toad'),
    lore: 'Batrachien géant gonflé de miasmes anciens, gardien des ruines englouties.',
  },
  dune_viper: {
    typeId: 'dune_viper',
    portraitPath: './assets/characters/thorn_wolf.png',
    zoneLabel: 'Désert des Dunes Dorées & Oasis',
    lockedZoneHint: 'Glisse entre les obélisques du Désert des Dunes Dorées',
    materialSound: ENEMIES.dune_viper.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.dune_viper.materialSound],
    sensitivities: ['Givre (Patte-givrée)', 'Attaques de zone'],
    resistances: ['Feu', 'Poison'],
    statusInflicted: collectInflictedStatuses('dune_viper'),
    statusVulnerabilities: ['chill', 'stun'],
    statusImmunities: ['poison'],
    skills: buildSkills('dune_viper'),
    lore: 'Serpent doré ultra-rapide qui surgit du sable chaud pour frapper d’un venin brûlant.',
  },
  obsidian_spider: {
    typeId: 'obsidian_spider',
    portraitPath: './assets/characters/fishbone_skeleton.png',
    zoneLabel: 'Terres Volcaniques de Drak-Miaou',
    lockedZoneHint: 'Tisse ses toiles ardentes sur les Terres Volcaniques à l’Est',
    materialSound: ENEMIES.obsidian_spider.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.obsidian_spider.materialSound],
    sensitivities: ['Givre', 'Marteaux & Haches'],
    resistances: ['Feu'],
    statusInflicted: collectInflictedStatuses('obsidian_spider'),
    statusVulnerabilities: ['chill', 'shock'],
    statusImmunities: ['burn'],
    skills: buildSkills('obsidian_spider'),
    lore: 'Arachnide à carapace de verre volcanique dont les fils crépitent comme des braises.',
  },
  lava_knight: {
    typeId: 'lava_knight',
    portraitPath: './assets/characters/frost_golem.png',
    zoneLabel: 'Terres Volcaniques de Drak-Miaou',
    lockedZoneHint: 'Monte la garde près de la caldeira des Terres Volcaniques',
    materialSound: ENEMIES.lava_knight.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.lava_knight.materialSound],
    sensitivities: ['Givre (Patte-givrée)', 'Brise-posture'],
    resistances: ['Feu', 'Physique léger'],
    statusInflicted: collectInflictedStatuses('lava_knight'),
    statusVulnerabilities: ['chill', 'shock'],
    statusImmunities: ['burn', 'bleed'],
    skills: buildSkills('lava_knight'),
    lore: 'Armure animée forgée dans le magma par les anciens adorateurs de Drak-Miaou.',
  },
  boss_corsair_captain: {
    typeId: 'boss_corsair_captain',
    portraitPath: './assets/characters/boss_rat_king.png',
    zoneLabel: 'Donjon — Crique des Corsaires',
    lockedZoneHint: 'Règne sur la Crique des Corsaires (Côte des Corsaires, Niv. 5)',
    materialSound: ENEMIES.boss_corsair_captain.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_corsair_captain.materialSound],
    sensitivities: ['Foudre', 'Esquive parfaite'],
    resistances: ['Saignement'],
    statusInflicted: collectInflictedStatuses('boss_corsair_captain'),
    statusVulnerabilities: ['shock', 'chill'],
    statusImmunities: [],
    skills: buildSkills('boss_corsair_captain'),
    lore: 'Légendaire capitaine pirate des Sept Mers de Félingard, maître des bordées de canons.',
  },
  boss_swamp_hydra: {
    typeId: 'boss_swamp_hydra',
    portraitPath: './assets/characters/boss_rat_king.png',
    zoneLabel: 'Donjon — Sanctuaire Englouti',
    lockedZoneHint: 'Sommeille au fond du Sanctuaire Englouti (Marais, Niv. 8)',
    materialSound: ENEMIES.boss_swamp_hydra.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_swamp_hydra.materialSound],
    sensitivities: ['Feu (Flamme-ronron)', 'Foudre'],
    resistances: ['Poison', 'Eau'],
    statusInflicted: collectInflictedStatuses('boss_swamp_hydra'),
    statusVulnerabilities: ['burn', 'shock'],
    statusImmunities: ['poison'],
    skills: buildSkills('boss_swamp_hydra'),
    lore: 'Créature ancestrale des marécages protégée par un nuage de spores venimeuses.',
  },
  boss_sand_sphinx: {
    typeId: 'boss_sand_sphinx',
    portraitPath: './assets/characters/boss_dragon_claw.png',
    zoneLabel: 'Donjon — Tombeau du Sphinx',
    lockedZoneHint: 'Garde les secrets du Tombeau du Sphinx (Désert des Dunes, Niv. 11)',
    materialSound: ENEMIES.boss_sand_sphinx.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_sand_sphinx.materialSound],
    sensitivities: ['Givre', 'Brise-posture'],
    resistances: ['Feu'],
    statusInflicted: collectInflictedStatuses('boss_sand_sphinx'),
    statusVulnerabilities: ['chill', 'shock'],
    statusImmunities: ['burn', 'poison'],
    skills: buildSkills('boss_sand_sphinx'),
    lore: 'Colosse félin sculpté dans le grès d’or, gardien des énigmes de l’Oasis éternelle.',
  },
  boss_frost_colossus: {
    typeId: 'boss_frost_colossus',
    portraitPath: './assets/characters/frost_golem.png',
    zoneLabel: 'Donjon — Forge Glaciale',
    lockedZoneHint: 'Protège les enclumes antiques de la Forge Glaciale (Griffe-de-Roc, Niv. 15)',
    materialSound: ENEMIES.boss_frost_colossus.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.boss_frost_colossus.materialSound],
    sensitivities: ['Feu', 'Foudre'],
    resistances: ['Givre', 'Physique'],
    statusInflicted: collectInflictedStatuses('boss_frost_colossus'),
    statusVulnerabilities: ['burn', 'shock'],
    statusImmunities: ['chill', 'bleed', 'poison'],
    skills: buildSkills('boss_frost_colossus'),
    lore: 'Titan runique forgé au sommet de Griffe-de-Roc pour sceller les armes légendaires.',
  },
  mimic: {
    typeId: 'mimic',
    portraitPath: './assets/characters/boss_rat_king.png',
    zoneLabel: 'Félingard, Îles & Donjons',
    lockedZoneHint: 'Se fait passer pour un coffre aux trésors un peu partout dans le monde…',
    materialSound: ENEMIES.mimic.materialSound,
    materialLabel: ENEMY_MATERIAL_LABELS[ENEMIES.mimic.materialSound],
    sensitivities: ['Feu (Flamme-ronron)', 'Haches & Marteaux'],
    resistances: ['Embuscade (se méfier des coffres qui tremblent)'],
    statusInflicted: collectInflictedStatuses('mimic'),
    statusVulnerabilities: ['burn', 'stun', 'shock'],
    statusImmunities: ['poison'],
    skills: buildSkills('mimic'),
    lore: 'Prédateur polymorphe déguisé en coffre doré. Un discret frémissement de son couvercle trahit son appétit vorace !',
  },
};

export function getBestiaryMetadata(typeId: EnemyTypeId): BestiaryEntryMetadata {
  return BESTIARY_ENTRIES[typeId];
}
