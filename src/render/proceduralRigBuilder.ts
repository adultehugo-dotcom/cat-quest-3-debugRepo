import * as THREE from 'three';

// ============================================================================
// ProceduralRigBuilder — Skinning multi-segments (`THREE.SkinnedMesh` + `THREE.Skeleton`)
// & Contrôleurs d'animation biomécaniques par segments pour :
// 1. `slime_yarn` (`enemy_slime_new.glb` : 4 segments Body -> Head -> Head2 -> Head3)
// 2. `mouse_goblin` (`enemy_goblin_new.glb` : chaîne complète 19 os principaux sur 55)
// 3. `thorn_wolf` (`enemy_wolf_new.glb` : rig quadrupède 16 os injecté par poids de sommets)
// 4. `mayor_moustache` / Mai (`npc_start_mai.glb` : rig humanoïde 16 os hyper réaliste)
// ============================================================================

const _tmpEuler = new THREE.Euler();
const _tmpQuat = new THREE.Quaternion();
const _tmpScale = new THREE.Vector3();

function applyAdditiveBoneRotation(
  bone: THREE.Object3D | null | undefined,
  baseQuats: ReadonlyMap<THREE.Object3D, THREE.Quaternion>,
  rx: number,
  ry: number,
  rz: number,
): void {
  if (!bone) return;
  const baseQ = baseQuats.get(bone);
  if (!baseQ) return;
  _tmpEuler.set(rx, ry, rz, 'XYZ');
  _tmpQuat.setFromEuler(_tmpEuler);
  bone.quaternion.copy(baseQ).multiply(_tmpQuat);
}

function applyAdditiveBoneTranslation(
  bone: THREE.Object3D | null | undefined,
  basePositions: ReadonlyMap<THREE.Object3D, THREE.Vector3>,
  dx: number,
  dy: number,
  dz: number,
): void {
  if (!bone) return;
  const baseP = basePositions.get(bone);
  if (!baseP) return;
  bone.position.set(baseP.x + dx, baseP.y + dy, baseP.z + dz);
}

function applyAdditiveBoneScale(
  bone: THREE.Object3D | null | undefined,
  baseScales: ReadonlyMap<THREE.Object3D, THREE.Vector3>,
  sx: number,
  sy: number,
  sz: number,
): void {
  if (!bone) return;
  const baseS = baseScales.get(bone);
  if (!baseS) {
    bone.scale.set(sx, sy, sz);
    return;
  }
  _tmpScale.set(baseS.x * sx, baseS.y * sy, baseS.z * sz);
  bone.scale.copy(_tmpScale);
}

// ============================================================================
// 1. SLIME — Squelette gélatineux 9 os (`THREE.SkinnedMesh`) à conservation de
// volume & Contrôleur hydrostatique ultra-fluide (Body -> Head -> Head2 -> Head3
// + lobes latéraux CheekL/CheekR, lèvre/gueule Maw et noyaux oculaires EyeL/EyeR)
// ============================================================================

export interface SlimeBoneTransformState {
  rx: number;
  ry: number;
  rz: number;
  dx: number;
  dy: number;
  dz: number;
  sx: number;
  sy: number;
  sz: number;
}

export interface SlimeDynamicsState {
  initialized: boolean;
  lastTime: number;
  lastState: string;
  stateElapsed: number;
  gaitPhase: number;
  readonly crestPitchSpring: WolfSpring1D;
  readonly crestRollSpring: WolfSpring1D;
  readonly bellySquashSpring: WolfSpring1D;
  readonly mawLungeSpring: WolfSpring1D;
  readonly cheekPulseSpring: WolfSpring1D;
  readonly eyeBounceSpring: WolfSpring1D;
  readonly boneStates: Map<THREE.Object3D, SlimeBoneTransformState>;
}

export interface SlimeSegmentedRig {
  readonly body: THREE.Object3D | null;
  readonly head1: THREE.Object3D | null;
  readonly head2: THREE.Object3D | null;
  readonly head3: THREE.Object3D | null;
  readonly cheekL: THREE.Object3D | null;
  readonly cheekR: THREE.Object3D | null;
  readonly maw: THREE.Object3D | null;
  readonly eyeL: THREE.Object3D | null;
  readonly eyeR: THREE.Object3D | null;
  readonly baseQuats: Map<THREE.Object3D, THREE.Quaternion>;
  readonly basePositions: Map<THREE.Object3D, THREE.Vector3>;
  readonly baseScales: Map<THREE.Object3D, THREE.Vector3>;
  readonly rigHeight: number;
  readonly dynamics: SlimeDynamicsState;
}

/**
 * Répare et enrichit automatiquement le squelette du Slime (`enemy_slime_new.glb`) :
 * 1. Dans le fichier GLB brut, `Body` et `Head` sont frères sous `CharacterArmature`, `Head` a une
 *    rotation parasite de `+0.175 rad` hors bind-pose, et `Green_Blob001` (les yeux/visage) est
 *    lié à 100 % à `Head` tandis que `Green_Blob` (la membrane externe) est pondéré à `Head2`/`Head3`,
 *    ce qui provoquait une traversée des yeux hors du corps lors des flexions.
 * 2. Cette fonction réaligne la chaîne hiérarchique (`Body -> Head -> Head2 -> Head3`) en vraie
 *    bind-pose (`rotation = 0,0,0`), injecte 5 sous-os anatomiques (`Slime_CheekL`, `Slime_CheekR`,
 *    `Slime_Maw`, `Slime_EyeL`, `Slime_EyeR`) et recalcule des poids de sommets C2 continus et
 *    cohérents entre la membrane gélatineuse et les noyaux oculaires (0 bug visuel, 0 clipping).
 */
export function attachProceduralSlimeRig(sceneRoot: THREE.Group): void {
  const body = sceneRoot.getObjectByName('Body') as THREE.Bone | undefined;
  const head = sceneRoot.getObjectByName('Head') as THREE.Bone | undefined;
  const head2 = sceneRoot.getObjectByName('Head2') as THREE.Bone | undefined;
  const head3 = sceneRoot.getObjectByName('Head3') as THREE.Bone | undefined;
  if (!body || !head || !head2 || !head3) return;

  // Évite toute double initialisation sur un template déjà préparé
  if (sceneRoot.getObjectByName('Slime_Maw')) return;

  const skinnedMeshes: THREE.SkinnedMesh[] = [];
  sceneRoot.traverse((obj) => {
    const sm = obj as THREE.SkinnedMesh;
    if (sm.isSkinnedMesh && sm.geometry) {
      skinnedMeshes.push(sm);
    }
  });
  if (skinnedMeshes.length === 0) return;

  // 1. Remise en vraie bind-pose (0,0,0) conforme aux matrices boneInverses d'origine
  body.position.set(0, 0, 0);
  body.rotation.set(0, 0, 0);
  body.scale.set(1, 1, 1);

  head.position.set(0, 0.473, 0);
  head.rotation.set(0, 0, 0);
  head.scale.set(1, 1, 1);

  head2.position.set(0, 0.517, 0);
  head2.rotation.set(0, 0, 0);
  head2.scale.set(1, 1, 1);

  head3.position.set(0, 0.39, 0);
  head3.rotation.set(0, 0, 0);
  head3.scale.set(1, 1, 1);

  // Rétablit la vraie chaîne parentale Body -> Head -> Head2 -> Head3
  if (head.parent !== body) {
    body.add(head);
  }
  if (head2.parent !== head) {
    head.add(head2);
  }
  if (head3.parent !== head2) {
    head2.add(head3);
  }

  // 2. Ajout des 5 os de sous-segments anatomiques pour les joues, la gueule et les yeux
  const cheekL = new THREE.Bone();
  cheekL.name = 'Slime_CheekL';
  cheekL.position.set(0.62, 0.22, 0.1);
  head.add(cheekL);

  const cheekR = new THREE.Bone();
  cheekR.name = 'Slime_CheekR';
  cheekR.position.set(-0.62, 0.22, 0.1);
  head.add(cheekR);

  const maw = new THREE.Bone();
  maw.name = 'Slime_Maw';
  maw.position.set(0, 0.12, 0.68);
  head.add(maw);

  const eyeL = new THREE.Bone();
  eyeL.name = 'Slime_EyeL';
  eyeL.position.set(0.22, 0.42, 0.72);
  head.add(eyeL);

  const eyeR = new THREE.Bone();
  eyeR.name = 'Slime_EyeR';
  eyeR.position.set(-0.22, 0.42, 0.72);
  head.add(eyeR);

  sceneRoot.updateMatrixWorld(true);

  const allBones: THREE.Bone[] = [
    body, // 0: socle / pied ventouse
    head, // 1: abdomen / noyau central
    head2, // 2: dôme thoracique supérieur
    head3, // 3: crête / goutte sommitale
    cheekL, // 4: lobe latéral gauche
    cheekR, // 5: lobe latéral droit
    maw, // 6: lèvre / pseudopode frontal de morsure
    eyeL, // 7: globe oculaire gauche
    eyeR, // 8: globe oculaire droit
  ];

  // Bornes verticales globales du Slime
  let minY = Infinity;
  let maxY = -Infinity;
  for (const sm of skinnedMeshes) {
    const pos = sm.geometry.getAttribute('position');
    for (let i = 0; i < pos.count; i++) {
      const y = pos.getY(i);
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
    }
  }
  const H = Math.max(0.1, maxY - minY);

  // 3. Recalcul des poids C2 continus et solidaires entre la membrane et les yeux
  for (const sm of skinnedMeshes) {
    const geom = sm.geometry.clone();
    const pos = geom.getAttribute('position');
    const vCount = pos.count;
    const skinIndices = new Uint16Array(vCount * 4);
    const skinWeights = new Float32Array(vCount * 4);
    const isInnerEyeMesh = sm.name.includes('001') || vCount < 350;

    for (let i = 0; i < vCount; i++) {
      const x = pos.getX(i);
      const y = pos.getY(i);
      const z = pos.getZ(i);
      const yn = Math.max(0, Math.min(1, (y - minY) / H));

      const s1 = smootherstepC2(0.05, 0.36, yn);
      const s2 = smootherstepC2(0.38, 0.7, yn);
      const s3 = smootherstepC2(0.68, 0.95, yn);

      const idx4 = i * 4;
      if (isInnerEyeMesh) {
        // Les yeux suivent harmonieusement la courbure locale de Head + Head2 + leur os oculaire dédié
        const eyeBoneIdx = x >= 0 ? 7 : 8;
        const eyeInfluence = smootherstepC2(0.04, 0.26, Math.abs(x)) * 0.62;
        const rem = 1 - eyeInfluence;
        const wHead = rem * (1 - s2);
        const wHead2 = rem * s2;
        skinIndices[idx4] = eyeBoneIdx;
        skinIndices[idx4 + 1] = 1;
        skinIndices[idx4 + 2] = 2;
        skinIndices[idx4 + 3] = 0;
        skinWeights[idx4] = eyeInfluence;
        skinWeights[idx4 + 1] = wHead;
        skinWeights[idx4 + 2] = wHead2;
        skinWeights[idx4 + 3] = 0;
      } else {
        const wBody = 1 - s1;
        const wHeadRaw = s1 * (1 - s2);
        const wHead2 = s2 * (1 - s3);
        const wHead3 = s3;

        // Lobes latéraux (joues) et pseudopode frontal (gueule/lèvre)
        const midBand = smootherstepC2(0.1, 0.26, yn) * (1 - smootherstepC2(0.54, 0.72, yn));
        const wCheekL = midBand * smootherstepC2(0.24, 0.78, x) * smootherstepC2(-0.45, 0.12, z) * 0.64;
        const wCheekR = midBand * smootherstepC2(0.24, 0.78, -x) * smootherstepC2(-0.45, 0.12, z) * 0.64;
        const wMaw =
          smootherstepC2(0.08, 0.22, yn) *
          (1 - smootherstepC2(0.42, 0.58, yn)) *
          smootherstepC2(0.34, 0.82, z) *
          (1 - smootherstepC2(0.18, 0.54, Math.abs(x))) *
          0.74;

        const lobeSum = Math.min(0.85, (wCheekL + wCheekR + wMaw) * 0.65);
        const wHead = wHeadRaw * (1 - lobeSum);

        // Sélection des 4 influences principales triées par poids décroissant (zéro allocation)
        let b0 = 0,
          w0 = wBody;
        let b1 = 1,
          w1 = -1;
        let b2 = 2,
          w2 = -1;
        let b3 = 3,
          w3 = -1;

        const candsBone0 = 1,
          candsW0 = wHead;
        const candsBone1 = 2,
          candsW1 = wHead2;
        const candsBone2 = 3,
          candsW2 = wHead3;
        const candsBone3 = 4,
          candsW3 = wCheekL;
        const candsBone4 = 5,
          candsW4 = wCheekR;
        const candsBone5 = 6,
          candsW5 = wMaw;

        for (let c = 0; c < 6; c++) {
          const candBone =
            c === 0
              ? candsBone0
              : c === 1
                ? candsBone1
                : c === 2
                  ? candsBone2
                  : c === 3
                    ? candsBone3
                    : c === 4
                      ? candsBone4
                      : candsBone5;
          const candWeight =
            c === 0
              ? candsW0
              : c === 1
                ? candsW1
                : c === 2
                  ? candsW2
                  : c === 3
                    ? candsW3
                    : c === 4
                      ? candsW4
                      : candsW5;
          if (candWeight <= w3) continue;
          b3 = candBone;
          w3 = candWeight;
          if (w3 > w2) {
            const tb = b2,
              tw = w2;
            b2 = b3;
            w2 = w3;
            b3 = tb;
            w3 = tw;
          }
          if (w2 > w1) {
            const tb = b1,
              tw = w1;
            b1 = b2;
            w1 = w2;
            b2 = tb;
            w2 = tw;
          }
          if (w1 > w0) {
            const tb = b0,
              tw = w0;
            b0 = b1;
            w0 = w1;
            b1 = tb;
            w1 = tw;
          }
        }

        const norm = Math.max(1e-6, w0 + w1 + w2 + w3);
        skinIndices[idx4] = b0;
        skinIndices[idx4 + 1] = b1;
        skinIndices[idx4 + 2] = b2;
        skinIndices[idx4 + 3] = b3;
        skinWeights[idx4] = w0 / norm;
        skinWeights[idx4 + 1] = w1 / norm;
        skinWeights[idx4 + 2] = w2 / norm;
        skinWeights[idx4 + 3] = w3 / norm;
      }
    }

    geom.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(skinIndices, 4));
    geom.setAttribute('skinWeight', new THREE.Float32BufferAttribute(skinWeights, 4));
    sm.geometry = geom;
    sm.frustumCulled = false;
  }

  const sharedSkeleton = new THREE.Skeleton(allBones);
  for (const sm of skinnedMeshes) {
    sm.bind(sharedSkeleton);
  }
  sceneRoot.updateMatrixWorld(true);
}

export function extractSlimeSegmentedRig(modelRoot: THREE.Object3D): SlimeSegmentedRig | null {
  // Si un SkinnedMesh du Slime est présent mais pas encore enrichi en 9 os, on l'initialise à la volée
  if (modelRoot.getObjectByName('Body') && !modelRoot.getObjectByName('Slime_Maw')) {
    let hasSkinned = false;
    modelRoot.traverse((obj) => {
      if ((obj as THREE.SkinnedMesh).isSkinnedMesh) hasSkinned = true;
    });
    if (hasSkinned && modelRoot instanceof THREE.Group) {
      attachProceduralSlimeRig(modelRoot);
    }
  }

  const baseQuats = new Map<THREE.Object3D, THREE.Quaternion>();
  const basePositions = new Map<THREE.Object3D, THREE.Vector3>();
  const baseScales = new Map<THREE.Object3D, THREE.Vector3>();
  const boneStates = new Map<THREE.Object3D, SlimeBoneTransformState>();

  const grab = (name: string): THREE.Object3D | null => {
    const node = modelRoot.getObjectByName(name) ?? null;
    if (node) {
      // Force la rotation de référence à la vraie bind-pose (0,0,0) pour éliminer le biais +0.175 rad de Head
      if (name === 'Body' || name === 'Head' || name === 'Head2' || name === 'Head3') {
        node.rotation.set(0, 0, 0);
      }
      baseQuats.set(node, node.quaternion.clone());
      basePositions.set(node, node.position.clone());
      baseScales.set(node, node.scale.clone());
      boneStates.set(node, {
        rx: 0,
        ry: 0,
        rz: 0,
        dx: 0,
        dy: 0,
        dz: 0,
        sx: 1,
        sy: 1,
        sz: 1,
      });
    }
    return node;
  };

  const body = grab('Body');
  const head1 = grab('Head');
  const head2 = grab('Head2');
  const head3 = grab('Head3');
  const cheekL = grab('Slime_CheekL');
  const cheekR = grab('Slime_CheekR');
  const maw = grab('Slime_Maw');
  const eyeL = grab('Slime_EyeL');
  const eyeR = grab('Slime_EyeR');

  if (!body && !head1 && !head2 && !head3) return null;

  const h1Y = head1 ? head1.position.y : 0.473;
  const h2Y = head2 ? head2.position.y : 0.517;
  const h3Y = head3 ? head3.position.y : 0.39;
  const rigHeight = Math.max(0.5, h1Y + h2Y + h3Y);

  return {
    body,
    head1,
    head2,
    head3,
    cheekL,
    cheekR,
    maw,
    eyeL,
    eyeR,
    baseQuats,
    basePositions,
    baseScales,
    rigHeight,
    dynamics: {
      initialized: false,
      lastTime: 0,
      lastState: '',
      stateElapsed: 0,
      gaitPhase: 0,
      crestPitchSpring: { pos: 0, vel: 0 },
      crestRollSpring: { pos: 0, vel: 0 },
      bellySquashSpring: { pos: 0, vel: 0 },
      mawLungeSpring: { pos: 0, vel: 0 },
      cheekPulseSpring: { pos: 0, vel: 0 },
      eyeBounceSpring: { pos: 0, vel: 0 },
      boneStates,
    },
  };
}

function applyDampedSlimeBone(
  node: THREE.Object3D | null | undefined,
  rig: SlimeSegmentedRig,
  rx: number,
  ry: number,
  rz: number,
  dx: number,
  dy: number,
  dz: number,
  sx: number,
  sy: number,
  sz: number,
  blendAlpha: number,
): void {
  if (!node) return;
  const st = rig.dynamics.boneStates.get(node);
  if (st) {
    st.rx += (rx - st.rx) * blendAlpha;
    st.ry += (ry - st.ry) * blendAlpha;
    st.rz += (rz - st.rz) * blendAlpha;
    st.dx += (dx - st.dx) * blendAlpha;
    st.dy += (dy - st.dy) * blendAlpha;
    st.dz += (dz - st.dz) * blendAlpha;
    st.sx += (sx - st.sx) * blendAlpha;
    st.sy += (sy - st.sy) * blendAlpha;
    st.sz += (sz - st.sz) * blendAlpha;
    applyAdditiveBoneRotation(node, rig.baseQuats, st.rx, st.ry, st.rz);
    applyAdditiveBoneTranslation(node, rig.basePositions, st.dx, st.dy, st.dz);
    applyAdditiveBoneScale(node, rig.baseScales, st.sx, st.sy, st.sz);
  } else {
    applyAdditiveBoneRotation(node, rig.baseQuats, rx, ry, rz);
    applyAdditiveBoneTranslation(node, rig.basePositions, dx, dy, dz);
    applyAdditiveBoneScale(node, rig.baseScales, sx, sy, sz);
  }
}

/**
 * Contrôleur biomécanique hydrostatique & gélatineux à 9 segments du Slime (`slime_yarn`) :
 * - Conservation du volume : lorsqu'un segment s'écrase verticalement (`sy < 1`), ses axes
 *   horizontaux (`sx, sz ~ 1/sqrt(sy)`) et ses lobes latéraux (`cheekL`, `cheekR`) se dilatent,
 *   et inversement lors de l'élongation en bond.
 * - Transitions C1/C2 amorties + 6 ressorts secondaires sous-amortis (crête, ventre, gueule, joues, yeux).
 * - Attaque chorégraphiée selon le pattern (`yarn_bounce` ou `slime_gel_burst`) et `stateTimer` :
 *   1. `windup` (Succion & Mise sous pression hydrostatique) :
 *      - Le socle (`body`) s'étale en ventouse au sol, les étages `head1`, `head2`, `head3` s'écrasent
 *        vers le bas (`dy < 0`) et se cambrent en arrière pour emmagasiner l'énergie élastique.
 *      - Les joues (`cheekL`, `cheekR`) gonflent sous la pression interne avec des bulles vibratoires
 *        haute fréquence, la lèvre (`maw`) se rétracte et les yeux (`eyeL`, `eyeR`) se plissent.
 *   2. `recover` (Détente explosive, Fouetté de crête / Claquement de mâchoire & Ondes d'amorti) :
 *      - Phase A (0..32%) : propulsion hydrostatique explosive vers l'avant et le haut, extension
 *        successive de `body -> head1 -> head2 -> head3` avec retard de phase (effet coup de fouet),
 *        projection du pseudopode buccal (`maw`) vers la cible et écarquillement des yeux.
 *      - Phase B (32..65%) : impact d'écrasement (splat) au sol (`yarn_bounce`) ou déflagration
 *        radiale de gouttelettes (`slime_gel_burst`), compression verticale et rebond centrifuge des joues.
 *      - Phase C (65..100%) : oscillations gélatineuses amorties qui traversent les 4 étages de bas en haut.
 */
export function updateSlimeSegmentedRig(
  rig: SlimeSegmentedRig,
  state: string,
  time: number,
  seed: number,
  moveSpeed: number,
  stateTimer = 0,
  activePatternId?: string,
): void {
  const { dynamics } = rig;

  let rawDt = dynamics.initialized ? time - dynamics.lastTime : 0;
  const isDiscontinuousJump = !dynamics.initialized || rawDt < 0 || rawDt > 0.25;
  const dt = isDiscontinuousJump ? 0.016 : Math.max(0.001, rawDt);
  dynamics.lastTime = time;

  if (state !== dynamics.lastState || isDiscontinuousJump) {
    if (state !== dynamics.lastState) {
      dynamics.stateElapsed = 0;
      if (state === 'windup') {
        dynamics.bellySquashSpring.vel -= 3.8;
        dynamics.crestPitchSpring.vel -= 4.2;
        dynamics.cheekPulseSpring.vel += 4.5;
      } else if (state === 'recover') {
        dynamics.bellySquashSpring.vel += 6.8;
        dynamics.crestPitchSpring.vel += 9.5;
        dynamics.mawLungeSpring.vel += 8.2;
        dynamics.eyeBounceSpring.vel += 5.5;
      } else if (state === 'staggered') {
        dynamics.crestPitchSpring.vel -= 8.0;
        dynamics.crestRollSpring.vel += 6.5;
        dynamics.bellySquashSpring.vel -= 5.0;
        dynamics.eyeBounceSpring.vel -= 6.0;
      }
      dynamics.lastState = state;
    }
    if (!dynamics.initialized) {
      dynamics.gaitPhase = seed;
      dynamics.initialized = true;
    }
  } else {
    dynamics.stateElapsed += dt;
  }

  const blendAlpha = isDiscontinuousJump ? 1.0 : 1 - Math.exp(-20 * dt);

  // Cibles par défaut pour chacun des 9 segments
  let bodyRx = 0,
    bodyRy = 0,
    bodyRz = 0,
    bodyDx = 0,
    bodyDy = 0,
    bodyDz = 0,
    bodySx = 1,
    bodySy = 1,
    bodySz = 1;

  let h1Rx = 0,
    h1Ry = 0,
    h1Rz = 0,
    h1Dx = 0,
    h1Dy = 0,
    h1Dz = 0,
    h1Sx = 1,
    h1Sy = 1,
    h1Sz = 1;

  let h2Rx = 0,
    h2Ry = 0,
    h2Rz = 0,
    h2Dx = 0,
    h2Dy = 0,
    h2Dz = 0,
    h2Sx = 1,
    h2Sy = 1,
    h2Sz = 1;

  let h3Rx = 0,
    h3Ry = 0,
    h3Rz = 0,
    h3Dx = 0,
    h3Dy = 0,
    h3Dz = 0,
    h3Sx = 1,
    h3Sy = 1,
    h3Sz = 1;

  let cheekLDx = 0,
    cheekLDy = 0,
    cheekLDz = 0,
    cheekLSx = 1,
    cheekLSy = 1,
    cheekLSz = 1;
  let cheekRDx = 0,
    cheekRDy = 0,
    cheekRDz = 0,
    cheekRSx = 1,
    cheekRSy = 1,
    cheekRSz = 1;

  let mawRx = 0,
    mawDx = 0,
    mawDy = 0,
    mawDz = 0,
    mawSx = 1,
    mawSy = 1,
    mawSz = 1;

  let eyeLRx = 0,
    eyeLRy = 0,
    eyeLDx = 0,
    eyeLDy = 0,
    eyeLDz = 0,
    eyeLSx = 1,
    eyeLSy = 1,
    eyeLSz = 1;
  let eyeRRx = 0,
    eyeRRy = 0,
    eyeRDx = 0,
    eyeRDy = 0,
    eyeRDz = 0,
    eyeRSx = 1,
    eyeRSy = 1,
    eyeRSz = 1;

  if (state === 'windup') {
    // Compression hydrostatique progressive avant le bond ou l'éclat gélatineux (~0.85s..0.90s)
    const windupTotal = activePatternId === 'slime_gel_burst' ? 0.9 : 0.85;
    const progress =
      stateTimer > 0
        ? Math.max(0, Math.min(1, 1 - stateTimer / windupTotal))
        : Math.min(1, 0.72 + dynamics.stateElapsed * 0.9);
    const coil = smootherstepC2(0, 0.85, progress);

    // Frémissement de pression interne (bulles qui bouillonnent de bas en haut)
    const bubble1 = Math.sin(time * 26 + seed);
    const bubble2 = Math.sin(time * 26 + seed - 0.85);
    const bubble3 = Math.sin(time * 26 + seed - 1.7);
    const churn = Math.cos(time * 19 + seed);

    // Socle écrasé en ventouse large au sol (conservation du volume : Sy diminue, Sx/Sz augmentent)
    bodyRx = -0.18 * coil + bubble1 * 0.04;
    bodyRz = bubble1 * 0.035;
    bodySx = 1 + 0.22 * coil + bubble1 * 0.03;
    bodySy = 1 - 0.24 * coil - bubble1 * 0.025;
    bodySz = 1 + 0.2 * coil - bubble1 * 0.02;

    // Étage 1 (Abdomen) : s'abaisse fortement, recule pour armer la détente et gonfle latéralement
    h1Rx = -0.24 * coil + bubble1 * 0.06;
    h1Ry = bubble2 * 0.05;
    h1Rz = churn * 0.04;
    h1Dy = -0.065 * coil;
    h1Dz = -0.055 * coil;
    h1Sx = 1 + 0.16 * coil + bubble2 * 0.035;
    h1Sy = 1 - 0.16 * coil;
    h1Sz = 1 + 0.12 * coil;

    // Étage 2 (Dôme supérieur) : cambré en arrière avec déphasage élastique
    h2Rx = -0.28 * coil + bubble2 * 0.08;
    h2Ry = -bubble2 * 0.06;
    h2Rz = -churn * 0.05;
    h2Dy = -0.075 * coil;
    h2Dz = -0.06 * coil;
    h2Sx = 1 + 0.12 * coil - bubble2 * 0.03;
    h2Sy = 1 - 0.12 * coil + bubble2 * 0.03;
    h2Sz = 1 + 0.1 * coil;

    // Étage 3 (Crête sommitale) : fouette en arrière sous la tension maximale
    h3Rx = -0.22 * coil + bubble3 * 0.11;
    h3Rz = -bubble1 * 0.08;
    h3Dy = -0.055 * coil;
    h3Dz = -0.04 * coil;
    h3Sx = 1 + 0.08 * coil;
    h3Sy = 1 - 0.08 * coil + bubble3 * 0.04;
    h3Sz = 1 + 0.08 * coil;

    // Joues gonflées par la pression hydrostatique (pulsation asymétrique gauche/droite)
    cheekLDx = (0.12 + bubble1 * 0.035) * coil;
    cheekLDy = -0.03 * coil;
    cheekLSx = 1 + (0.24 + bubble1 * 0.06) * coil;
    cheekLSy = 1 - 0.12 * coil;
    cheekLSz = 1 + 0.18 * coil;

    cheekRDx = (-0.12 + bubble2 * 0.035) * coil;
    cheekRDy = -0.03 * coil;
    cheekRSx = 1 + (0.24 - bubble2 * 0.06) * coil;
    cheekRSy = 1 - 0.12 * coil;
    cheekRSz = 1 + 0.18 * coil;

    // Gueule/lèvre rétractée prête à jaillir
    mawRx = -0.18 * coil;
    mawDy = -0.03 * coil;
    mawDz = -0.08 * coil + bubble1 * 0.025;
    mawSx = 1 + 0.18 * coil;
    mawSy = 1 - 0.18 * coil;

    // Yeux plissés et concentrés sur la proie
    eyeLRx = 0.12 * coil;
    eyeLDy = -0.025 * coil;
    eyeLDz = -0.02 * coil;
    eyeLSx = 1 + 0.14 * coil;
    eyeLSy = 1 - 0.26 * coil + bubble1 * 0.04;

    eyeRRx = 0.12 * coil;
    eyeRDy = -0.025 * coil;
    eyeRDz = -0.02 * coil;
    eyeRSx = 1 + 0.14 * coil;
    eyeRSy = 1 - 0.26 * coil - bubble1 * 0.04;
  } else if (state === 'recover') {
    // Détente explosive multi-phases (~0.55s..0.60s)
    const recoverTotal = activePatternId === 'slime_gel_burst' ? 0.6 : 0.55;
    if (stateTimer > 0) {
      const rawProg = Math.max(0, Math.min(1, 1 - stateTimer / recoverTotal));

      if (activePatternId === 'slime_gel_burst') {
        // Éclat Gélatineux (AoE poison) : éruption verticale + onde de choc centrifuge à 360°
        const swell = Math.sin(Math.min(1, rawProg / 0.36) * Math.PI);
        const burst = smootherstepC2(0.22, 0.45, rawProg) * (1 - smootherstepC2(0.68, 0.96, rawProg));
        const afterRipple = Math.sin(rawProg * Math.PI * 5) * Math.exp(-rawProg * 2.8);

        bodyDy = 0.16 * swell;
        bodySx = 1 - 0.16 * swell + 0.34 * burst + afterRipple * 0.08;
        bodySy = 1 + 0.28 * swell - 0.32 * burst - afterRipple * 0.1;
        bodySz = 1 - 0.16 * swell + 0.34 * burst + afterRipple * 0.08;

        h1Rx = 0.16 * swell - 0.12 * burst + afterRipple * 0.14;
        h1Dy = 0.09 * swell - 0.06 * burst;
        h1Sx = 1 - 0.12 * swell + 0.28 * burst;
        h1Sy = 1 + 0.22 * swell - 0.24 * burst;
        h1Sz = 1 - 0.12 * swell + 0.28 * burst;

        h2Rx = 0.24 * swell + afterRipple * 0.22;
        h2Rz = afterRipple * 0.16;
        h2Dy = 0.11 * swell - 0.05 * burst;

        h3Rx = 0.34 * swell + afterRipple * 0.3;
        h3Rz = -afterRipple * 0.22;
        h3Dy = 0.09 * swell;

        cheekLDx = 0.22 * burst;
        cheekLSx = 1 + 0.38 * burst;
        cheekRDx = -0.22 * burst;
        cheekRSx = 1 + 0.38 * burst;

        mawDz = 0.18 * burst;
        mawSx = 1 + 0.32 * burst;
        mawSy = 1 + 0.24 * burst;

        eyeLSx = 1 + 0.24 * swell;
        eyeLSy = 1 + 0.24 * swell;
        eyeRSx = 1 + 0.24 * swell;
        eyeRSy = 1 + 0.24 * swell;
      } else {
        // Bond Peloteux & Morsure Fouettée (`yarn_bounce`) :
        // Phase 1 (0..38%) : Détente catapultée en arc aérien + coup de fouet séquentiel Body -> Head -> Head2 -> Head3 + projection du pseudopode buccal (Maw)
        // Phase 2 (35..70%) : Impact d'écrasement (Splat) au sol avec étalement radial hydrostatique
        // Phase 3 (65..100%) : Rebond gélatineux amorti (Jello ring-down)
        const launchArc = Math.sin(Math.min(1, rawProg / 0.48) * Math.PI);
        const whip1 = Math.sin(Math.max(0, Math.min(1, (rawProg - 0.02) / 0.44)) * Math.PI);
        const whip2 = Math.sin(Math.max(0, Math.min(1, (rawProg - 0.09) / 0.46)) * Math.PI);
        const whip3 = Math.sin(Math.max(0, Math.min(1, (rawProg - 0.16) / 0.48)) * Math.PI);
        const splat = smootherstepC2(0.4, 0.58, rawProg) * (1 - smootherstepC2(0.76, 1.0, rawProg));
        const jello = Math.sin((rawProg - 0.5) * Math.PI * 5.5) * smootherstepC2(0.45, 0.6, rawProg) * (1 - rawProg);

        bodyRx = 0.2 * whip1 - 0.1 * splat + jello * 0.12;
        bodyDy = 0.24 * launchArc - 0.03 * splat;
        bodyDz = 0.16 * whip1;
        bodySx = 1 - 0.14 * launchArc + 0.26 * splat - jello * 0.08;
        bodySy = 1 + 0.22 * launchArc - 0.28 * splat + jello * 0.12;
        bodySz = 1 + 0.12 * launchArc + 0.24 * splat - jello * 0.08;

        h1Rx = 0.32 * whip1 - 0.14 * splat + jello * 0.18;
        h1Dy = 0.06 * whip1 - 0.06 * splat;
        h1Dz = 0.09 * whip1;
        h1Sx = 1 - 0.1 * launchArc + 0.2 * splat;
        h1Sy = 1 + 0.16 * launchArc - 0.2 * splat;
        h1Sz = 1 + 0.14 * launchArc + 0.18 * splat;

        h2Rx = 0.38 * whip2 - 0.12 * splat + jello * 0.25;
        h2Dy = 0.07 * whip2 - 0.05 * splat;
        h2Dz = 0.11 * whip2;

        h3Rx = 0.44 * whip3 - 0.08 * splat + jello * 0.32;
        h3Dy = 0.07 * whip3 - 0.04 * splat;
        h3Dz = 0.09 * whip3;

        // Pseudopode buccal projeté loin devant pour happer la cible
        mawRx = 0.25 * whip1;
        mawDy = 0.02 * whip1;
        mawDz = 0.22 * whip1 + 0.06 * splat;
        mawSx = 1 + 0.24 * whip1;
        mawSy = 1 + 0.2 * whip1 - 0.15 * splat;
        mawSz = 1 + 0.35 * whip1;

        // Joues aspirées pendant l'élongation du bond puis éjectées latéralement au splat
        cheekLDx = -0.06 * launchArc + 0.16 * splat;
        cheekLSx = 1 - 0.1 * launchArc + 0.28 * splat;
        cheekRDx = 0.06 * launchArc - 0.16 * splat;
        cheekRSx = 1 - 0.1 * launchArc + 0.28 * splat;

        // Yeux projetés vers l'avant avec inertie lors de la morsure
        eyeLDz = 0.05 * whip1;
        eyeLSx = 1 + 0.16 * whip1;
        eyeLSy = 1 + 0.18 * whip1 - 0.22 * splat;
        eyeRDz = 0.05 * whip1;
        eyeRSx = 1 + 0.16 * whip1;
        eyeRSy = 1 + 0.18 * whip1 - 0.22 * splat;
      }
    } else {
      // Mode continu/test (sans stateTimer) : onde fouettée séquentielle à haute réactivité
      const whip1 = Math.sin(time * 20);
      const whip2 = Math.sin(time * 20 - 0.55);
      const whip3 = Math.sin(time * 20 - 1.1);
      const lift = Math.max(0, whip1);

      bodyRx = 0.22 * whip1;
      bodyDy = 0.08 * lift;
      bodySx = 1 - 0.08 * whip1;
      bodySy = 1 + 0.12 * whip1;
      bodySz = 1 + 0.1 * whip1;

      h1Rx = 0.32 * whip1;
      h1Dy = 0.045 * whip1;
      h1Dz = 0.075 * whip1;

      h2Rx = 0.4 * whip2;
      h2Dy = 0.055 * whip2;
      h2Dz = 0.095 * whip2;

      h3Rx = 0.46 * whip3;
      h3Dy = 0.065 * whip3;
      h3Dz = 0.085 * whip3;

      mawDz = 0.16 * Math.max(0, whip1);
      mawSx = 1 + 0.2 * Math.max(0, whip1);
      mawSz = 1 + 0.25 * Math.max(0, whip1);
    }
  } else if (state === 'staggered') {
    // Onde de choc hydrostatique chaotique : ballotement multi-axes désynchronisé sur les 4 étages,
    // joues qui vibrent et yeux étourdis asymétriques
    const w0 = Math.sin(time * 26 + seed);
    const w1 = Math.sin(time * 26 + seed - 0.8);
    const w2 = Math.sin(time * 26 + seed - 1.6);
    const w3 = Math.sin(time * 26 + seed - 2.4);
    const decay = Math.exp(-dynamics.stateElapsed * 1.4);

    bodyRx = -0.1 * decay + w0 * 0.14;
    bodyRy = w1 * 0.12;
    bodyRz = w0 * 0.15;
    bodySx = 1 + 0.12 * decay + w0 * 0.06;
    bodySy = 1 - 0.14 * decay - w0 * 0.06;
    bodySz = 1 + 0.12 * decay - w1 * 0.06;

    h1Rx = -0.12 * decay + w1 * 0.22;
    h1Ry = w2 * 0.16;
    h1Rz = -w1 * 0.19;
    h1Dy = -0.04 * decay;
    h1Dz = -0.05 * decay;

    h2Rx = w2 * 0.28;
    h2Ry = -w3 * 0.18;
    h2Rz = w2 * 0.23;

    h3Rx = w3 * 0.34;
    h3Ry = w0 * 0.2;
    h3Rz = -w3 * 0.27;

    cheekLDx = 0.08 + w1 * 0.06;
    cheekLSx = 1 + 0.15 + w1 * 0.1;
    cheekRDx = -0.08 + w2 * 0.06;
    cheekRSx = 1 + 0.15 - w2 * 0.1;

    eyeLDy = w1 * 0.035;
    eyeLSy = 0.78 + w0 * 0.14;
    eyeRDy = -w1 * 0.035;
    eyeRSy = 0.78 - w0 * 0.14;
  } else if (state === 'chase' || moveSpeed > 0.25) {
    // Locomotion péristaltique & bonds gélatineux :
    // - Le socle (`body`) pousse le sol, décolle en arc souple (`bodyDy >= 0`) et s'écrase avec
    //   conservation de volume à chaque réception.
    // - Une onde progressive verticale et longitudinale traverse `Body -> Head -> Head2 -> Head3`
    //   avec un retard de phase constant (`0.65 rad` par étage), donnant une vraie inertie fluide.
    const speedNorm = Math.max(0.45, Math.min(1.35, moveSpeed / 3.6));
    const cadence = 9.2 + speedNorm * 1.6;
    const phase = isDiscontinuousJump
      ? time * 10.5 + seed
      : (dynamics.gaitPhase += dt * cadence);

    const s0 = Math.sin(phase);
    const c0 = Math.cos(phase);
    const s1 = Math.sin(phase - 0.65);
    const s2 = Math.sin(phase - 1.3);
    const s3 = Math.sin(phase - 1.95);
    const sway = Math.cos(phase * 0.5);

    // Phase aérienne (`s0 > 0`) vs phase de compression d'appui au sol (`s0 < 0`)
    const airLift = Math.max(0, s0);
    const groundSquash = Math.max(0, -s0);

    bodyRx = (c0 * 0.16 + 0.06) * speedNorm;
    bodyRy = sway * 0.08;
    bodyRz = sway * 0.09;
    bodyDy = airLift * 0.16 * speedNorm;
    bodyDz = c0 * 0.05 * speedNorm;
    bodySx = 1 + (groundSquash * 0.16 - airLift * 0.09) * speedNorm;
    bodySy = 1 + (airLift * 0.15 - groundSquash * 0.18) * speedNorm;
    bodySz = 1 + (groundSquash * 0.14 - airLift * 0.06) * speedNorm;

    h1Rx = s1 * 0.24 * speedNorm;
    h1Ry = -sway * 0.1;
    h1Rz = -sway * 0.13;
    h1Dy = Math.max(-0.035, s1 * 0.065) * speedNorm;
    h1Dz = s1 * 0.045 * speedNorm;
    h1Sx = 1 - s1 * 0.08 * speedNorm;
    h1Sy = 1 + s1 * 0.1 * speedNorm;
    h1Sz = 1 - s1 * 0.06 * speedNorm;

    h2Rx = s2 * 0.3 * speedNorm;
    h2Ry = sway * 0.12;
    h2Rz = sway * 0.16;
    h2Dy = Math.max(-0.045, s2 * 0.08) * speedNorm;
    h2Dz = s2 * 0.055 * speedNorm;

    h3Rx = s3 * 0.36 * speedNorm;
    h3Ry = -sway * 0.14;
    h3Rz = -sway * 0.2;
    h3Dy = Math.max(-0.045, s3 * 0.09) * speedNorm;
    h3Dz = s3 * 0.055 * speedNorm;

    // Ballottement secondaire des joues, de la lèvre et des yeux à chaque bond
    cheekLDx = groundSquash * 0.09 * speedNorm;
    cheekLDy = -s1 * 0.03;
    cheekLSx = 1 + groundSquash * 0.16 * speedNorm;

    cheekRDx = -groundSquash * 0.09 * speedNorm;
    cheekRDy = -s1 * 0.03;
    cheekRSx = 1 + groundSquash * 0.16 * speedNorm;

    mawDz = Math.max(0, s1) * 0.07 * speedNorm;
    mawSy = 1 + s1 * 0.1;

    eyeLDy = s2 * 0.025;
    eyeLSy = 1 + airLift * 0.08 - groundSquash * 0.1;
    eyeRDy = s2 * 0.025;
    eyeRSy = 1 + airLift * 0.08 - groundSquash * 0.1;
  } else {
    // Repos organique vivant : onde de tension superficielle qui remonte lentement les 4 étages,
    // respiration hydrostatique à volume constant, curiosité du regard et clignement occasionnel des yeux
    const phase = time * 4.2 + seed;
    const b0 = Math.sin(phase);
    const b1 = Math.sin(phase - 0.7);
    const b2 = Math.sin(phase - 1.4);
    const b3 = Math.sin(phase - 2.1);
    const look = Math.sin(time * 1.9 + seed * 1.3);
    // Clignement doux périodique toutes les ~4.5 secondes
    const blinkWave = Math.pow(Math.max(0, Math.sin(time * 0.7 + seed * 2.1)), 28);

    bodyRx = b0 * 0.055;
    bodyRy = look * 0.05;
    bodyRz = b1 * 0.045;
    bodySx = 1 - b0 * 0.035;
    bodySy = 1 + b0 * 0.05;
    bodySz = 1 - b0 * 0.035;

    h1Rx = b1 * 0.095;
    h1Ry = look * 0.1;
    h1Rz = -b1 * 0.075;
    h1Dy = b1 * 0.026;
    h1Sx = 1 - b1 * 0.03;
    h1Sy = 1 + b1 * 0.04;
    h1Sz = 1 - b1 * 0.03;

    h2Rx = b2 * 0.135;
    h2Ry = look * 0.12;
    h2Rz = b2 * 0.1;
    h2Dy = b2 * 0.035;

    h3Rx = b3 * 0.175;
    h3Ry = -look * 0.08;
    h3Rz = -b3 * 0.13;
    h3Dy = b3 * 0.04;

    cheekLDx = -b1 * 0.025;
    cheekLSx = 1 - b1 * 0.05;
    cheekRDx = b1 * 0.025;
    cheekRSx = 1 - b1 * 0.05;

    mawDz = Math.max(0, b1) * 0.025;

    eyeLRy = look * 0.08;
    eyeLDx = look * 0.02;
    eyeLSy = 1 - blinkWave * 0.75;
    eyeRRy = look * 0.08;
    eyeRDx = look * 0.02;
    eyeRSy = 1 - blinkWave * 0.75;
  }

  // Intégration des 6 ressorts gélatineux sous-amortis (jiggle physics hydrostatique)
  const crestPitchDyn = stepWolfSpring1D(dynamics.crestPitchSpring, h3Rx, 190, 10, dt);
  const crestRollDyn = stepWolfSpring1D(dynamics.crestRollSpring, h3Rz, 175, 9.5, dt);
  const bellySquashDyn = stepWolfSpring1D(dynamics.bellySquashSpring, bodySy - 1, 210, 11, dt);
  const mawLungeDyn = stepWolfSpring1D(dynamics.mawLungeSpring, mawDz, 240, 13, dt);
  const cheekPulseDyn = stepWolfSpring1D(dynamics.cheekPulseSpring, cheekLSx - 1, 200, 10.5, dt);
  const eyeBounceDyn = stepWolfSpring1D(dynamics.eyeBounceSpring, eyeLDy, 220, 12, dt);

  // Conservation stricte du volume sur le socle via le ressort hydrostatique
  const finalBodySy = Math.max(0.58, Math.min(1.45, (bodySy - 1) * 0.65 + bellySquashDyn * 0.35 + 1));
  const invSqrtBodySy = 1 / Math.sqrt(finalBodySy);
  const finalBodySx = bodySx * 0.5 + invSqrtBodySy * 0.5;
  const finalBodySz = bodySz * 0.5 + invSqrtBodySy * 0.5;

  applyDampedSlimeBone(
    rig.body,
    rig,
    bodyRx,
    bodyRy,
    bodyRz,
    bodyDx,
    bodyDy,
    bodyDz,
    finalBodySx,
    finalBodySy,
    finalBodySz,
    blendAlpha,
  );

  applyDampedSlimeBone(
    rig.head1,
    rig,
    h1Rx,
    h1Ry,
    h1Rz,
    h1Dx,
    h1Dy,
    h1Dz,
    h1Sx,
    h1Sy,
    h1Sz,
    blendAlpha,
  );

  applyDampedSlimeBone(
    rig.head2,
    rig,
    h2Rx * 0.7 + crestPitchDyn * 0.3,
    h2Ry,
    h2Rz * 0.7 + crestRollDyn * 0.3,
    h2Dx,
    h2Dy,
    h2Dz,
    h2Sx,
    h2Sy,
    h2Sz,
    blendAlpha,
  );

  applyDampedSlimeBone(
    rig.head3,
    rig,
    h3Rx * 0.55 + crestPitchDyn * 0.45,
    h3Ry,
    h3Rz * 0.55 + crestRollDyn * 0.45,
    h3Dx,
    h3Dy,
    h3Dz,
    h3Sx,
    h3Sy,
    h3Sz,
    blendAlpha,
  );

  if (rig.cheekL) {
    const cSx = 1 + (cheekLSx - 1) * 0.6 + cheekPulseDyn * 0.4;
    applyDampedSlimeBone(
      rig.cheekL,
      rig,
      0,
      0,
      0,
      cheekLDx,
      cheekLDy,
      cheekLDz,
      cSx,
      cheekLSy,
      cheekLSz,
      blendAlpha,
    );
  }
  if (rig.cheekR) {
    const cSx = 1 + (cheekRSx - 1) * 0.6 + cheekPulseDyn * 0.4;
    applyDampedSlimeBone(
      rig.cheekR,
      rig,
      0,
      0,
      0,
      cheekRDx,
      cheekRDy,
      cheekRDz,
      cSx,
      cheekRSy,
      cheekRSz,
      blendAlpha,
    );
  }
  if (rig.maw) {
    applyDampedSlimeBone(
      rig.maw,
      rig,
      mawRx,
      0,
      0,
      mawDx,
      mawDy,
      mawDz * 0.6 + mawLungeDyn * 0.4,
      mawSx,
      mawSy,
      mawSz,
      blendAlpha,
    );
  }
  if (rig.eyeL) {
    applyDampedSlimeBone(
      rig.eyeL,
      rig,
      eyeLRx,
      eyeLRy,
      0,
      eyeLDx,
      eyeLDy * 0.6 + eyeBounceDyn * 0.4,
      eyeLDz,
      eyeLSx,
      eyeLSy,
      eyeLSz,
      blendAlpha,
    );
  }
  if (rig.eyeR) {
    applyDampedSlimeBone(
      rig.eyeR,
      rig,
      eyeRRx,
      eyeRRy,
      0,
      eyeRDx,
      eyeRDy * 0.6 + eyeBounceDyn * 0.4,
      eyeRDz,
      eyeRSx,
      eyeRSy,
      eyeRSz,
      blendAlpha,
    );
  }
}

// ============================================================================
// 2. GOBELIN — Animation squelettique complète 19 segments (`enemy_goblin_new.glb`)
// ============================================================================

export interface GoblinSegmentedRig {
  readonly pelvis: THREE.Object3D | null;
  readonly spine1: THREE.Object3D | null;
  readonly spine2: THREE.Object3D | null;
  readonly spine3: THREE.Object3D | null;
  readonly neck: THREE.Object3D | null;
  readonly head: THREE.Object3D | null;
  readonly clavicleL: THREE.Object3D | null;
  readonly clavicleR: THREE.Object3D | null;
  readonly upperarmL: THREE.Object3D | null;
  readonly upperarmR: THREE.Object3D | null;
  readonly lowerarmL: THREE.Object3D | null;
  readonly lowerarmR: THREE.Object3D | null;
  readonly handL: THREE.Object3D | null;
  readonly handR: THREE.Object3D | null;
  readonly thighL: THREE.Object3D | null;
  readonly thighR: THREE.Object3D | null;
  readonly calfL: THREE.Object3D | null;
  readonly calfR: THREE.Object3D | null;
  readonly footL: THREE.Object3D | null;
  readonly footR: THREE.Object3D | null;
  readonly ballL: THREE.Object3D | null;
  readonly ballR: THREE.Object3D | null;
  readonly baseQuats: Map<THREE.Object3D, THREE.Quaternion>;
  readonly basePositions: Map<THREE.Object3D, THREE.Vector3>;
}

export function extractGoblinSegmentedRig(modelRoot: THREE.Object3D): GoblinSegmentedRig | null {
  const baseQuats = new Map<THREE.Object3D, THREE.Quaternion>();
  const basePositions = new Map<THREE.Object3D, THREE.Vector3>();
  const grab = (name: string): THREE.Object3D | null => {
    const b = modelRoot.getObjectByName(name) ?? null;
    if (b) {
      baseQuats.set(b, b.quaternion.clone());
      basePositions.set(b, b.position.clone());
    }
    return b;
  };
  const pelvis = grab('pelvis');
  const spine1 = grab('spine_01');
  const spine2 = grab('spine_02');
  const spine3 = grab('spine_03');
  const neck = grab('neck_01');
  const head = grab('Head');
  const clavicleL = grab('clavicle_l');
  const clavicleR = grab('clavicle_r');
  const upperarmL = grab('upperarm_l');
  const upperarmR = grab('upperarm_r');
  const lowerarmL = grab('lowerarm_l');
  const lowerarmR = grab('lowerarm_r');
  const handL = grab('hand_l');
  const handR = grab('hand_r');
  const thighL = grab('thigh_l');
  const thighR = grab('thigh_r');
  const calfL = grab('calf_l');
  const calfR = grab('calf_r');
  const footL = grab('foot_l');
  const footR = grab('foot_r');
  const ballL = grab('ball_l');
  const ballR = grab('ball_r');

  if (!upperarmL && !upperarmR && !thighL && !thighR) return null;
  return {
    pelvis,
    spine1,
    spine2,
    spine3,
    neck,
    head,
    clavicleL,
    clavicleR,
    upperarmL,
    upperarmR,
    lowerarmL,
    lowerarmR,
    handL,
    handR,
    thighL,
    thighR,
    calfL,
    calfR,
    footL,
    footR,
    ballL,
    ballR,
    baseQuats,
    basePositions,
  };
}

export function updateGoblinSegmentedRig(
  rig: GoblinSegmentedRig,
  state: string,
  time: number,
  seed: number,
  moveSpeed: number,
): void {
  const { baseQuats } = rig;
  if (state === 'windup') {
    // Armement féroce du gourdin : torsion en chaîne (bassin -> 3 vertèbres -> clavicule -> bras/poignet)
    const tremble = Math.sin(time * 24) * 0.08;
    applyAdditiveBoneRotation(rig.pelvis, baseQuats, -0.08, 0.18, 0);
    applyAdditiveBoneRotation(rig.spine1, baseQuats, -0.1, 0.14, 0);
    applyAdditiveBoneRotation(rig.spine2, baseQuats, -0.12, 0.16, 0);
    applyAdditiveBoneRotation(rig.spine3, baseQuats, -0.14, 0.18, -0.06);
    applyAdditiveBoneRotation(rig.neck, baseQuats, 0.1, -0.14, 0);
    applyAdditiveBoneRotation(rig.head, baseQuats, 0.18 + tremble, -0.2, 0.08);
    applyAdditiveBoneRotation(rig.clavicleR, baseQuats, -0.22, 0.15, -0.18);
    applyAdditiveBoneRotation(rig.upperarmR, baseQuats, -1.05 + tremble, 0.22, -0.32);
    applyAdditiveBoneRotation(rig.lowerarmR, baseQuats, 0.58 + tremble, 0, 0.15);
    applyAdditiveBoneRotation(rig.handR, baseQuats, -0.35, 0.12, 0);
    applyAdditiveBoneRotation(rig.clavicleL, baseQuats, 0.12, -0.15, 0.1);
    applyAdditiveBoneRotation(rig.upperarmL, baseQuats, 0.38, -0.2, 0.25);
    applyAdditiveBoneRotation(rig.lowerarmL, baseQuats, 0.45, 0, -0.12);
    applyAdditiveBoneRotation(rig.thighL, baseQuats, -0.38, 0.08, 0);
    applyAdditiveBoneRotation(rig.calfL, baseQuats, 0.46, 0, 0);
    applyAdditiveBoneRotation(rig.footL, baseQuats, -0.15, 0, 0);
    applyAdditiveBoneRotation(rig.thighR, baseQuats, 0.28, -0.08, 0);
    applyAdditiveBoneRotation(rig.calfR, baseQuats, 0.25, 0, 0);
    applyAdditiveBoneRotation(rig.footR, baseQuats, -0.12, 0, 0);
  } else if (state === 'recover') {
    // Frappe explosive du gourdin vers l'avant avec fouetté du poignet et fente des jambes
    const strike = Math.sin(time * 18) * 0.5 + 0.5;
    applyAdditiveBoneRotation(rig.pelvis, baseQuats, 0.14 * strike, -0.22 * strike, 0);
    applyAdditiveBoneRotation(rig.spine1, baseQuats, 0.16 * strike, -0.18 * strike, 0);
    applyAdditiveBoneRotation(rig.spine2, baseQuats, 0.2 * strike, -0.2 * strike, 0);
    applyAdditiveBoneRotation(rig.spine3, baseQuats, 0.24 * strike, -0.24 * strike, 0.08 * strike);
    applyAdditiveBoneRotation(rig.neck, baseQuats, -0.1 * strike, 0.15 * strike, 0);
    applyAdditiveBoneRotation(rig.head, baseQuats, -0.14 * strike, 0.22 * strike, -0.06);
    applyAdditiveBoneRotation(rig.clavicleR, baseQuats, 0.25 * strike, -0.18 * strike, 0.12);
    applyAdditiveBoneRotation(rig.upperarmR, baseQuats, 0.92 * strike, -0.24 * strike, 0.22);
    applyAdditiveBoneRotation(rig.lowerarmR, baseQuats, -0.45 * strike, 0, -0.12);
    applyAdditiveBoneRotation(rig.handR, baseQuats, 0.52 * strike, 0, 0);
    applyAdditiveBoneRotation(rig.upperarmL, baseQuats, -0.48 * strike, 0.15, 0.2);
    applyAdditiveBoneRotation(rig.lowerarmL, baseQuats, 0.35, 0, 0);
    applyAdditiveBoneRotation(rig.thighL, baseQuats, 0.42 * strike, 0, 0);
    applyAdditiveBoneRotation(rig.calfL, baseQuats, -0.35 * strike, 0, 0);
    applyAdditiveBoneRotation(rig.thighR, baseQuats, -0.36 * strike, 0, 0);
    applyAdditiveBoneRotation(rig.calfR, baseQuats, 0.48 * strike, 0, 0);
  } else if (state === 'staggered') {
    // Recul déséquilibré sur impact
    const flinch = Math.sin(time * 22);
    applyAdditiveBoneRotation(rig.pelvis, baseQuats, -0.15, flinch * 0.12, flinch * 0.08);
    applyAdditiveBoneRotation(rig.spine1, baseQuats, -0.14, -flinch * 0.1, 0);
    applyAdditiveBoneRotation(rig.spine2, baseQuats, -0.18, flinch * 0.14, 0);
    applyAdditiveBoneRotation(rig.spine3, baseQuats, -0.16, 0, flinch * 0.12);
    applyAdditiveBoneRotation(rig.head, baseQuats, -0.28 + flinch * 0.15, flinch * 0.2, 0);
    applyAdditiveBoneRotation(rig.upperarmL, baseQuats, -0.4, 0, 0.35 + flinch * 0.15);
    applyAdditiveBoneRotation(rig.upperarmR, baseQuats, -0.45, 0, -0.35 - flinch * 0.15);
  } else if (state === 'chase' || moveSpeed > 0.25) {
    // Course sournoise de gobelin : buste penché en avant, contre-rotation bassin/épaules, cycle complet cuisse-mollet-cheville-orteils
    const cycle = time * 12.5 + seed;
    const s = Math.sin(cycle);
    const c = Math.cos(cycle);
    const doubleStep = Math.sin(cycle * 2);
    const liftL = Math.max(0, -s);
    const liftR = Math.max(0, s);

    applyAdditiveBoneRotation(rig.pelvis, baseQuats, 0.08 + doubleStep * 0.04, -s * 0.14, c * 0.06);
    applyAdditiveBoneRotation(rig.spine1, baseQuats, 0.1, s * 0.08, -c * 0.04);
    applyAdditiveBoneRotation(rig.spine2, baseQuats, 0.12, s * 0.1, -c * 0.04);
    applyAdditiveBoneRotation(rig.spine3, baseQuats, 0.12, s * 0.12, 0);
    applyAdditiveBoneRotation(rig.neck, baseQuats, -0.14, -s * 0.08, 0);
    applyAdditiveBoneRotation(rig.head, baseQuats, -0.16 + doubleStep * 0.05, -s * 0.12, c * 0.05);

    // Jambes : attaque du talon, flexion du genou au passage et poussée de la pointe (ball)
    applyAdditiveBoneRotation(rig.thighL, baseQuats, s * 0.68, 0, 0.04);
    applyAdditiveBoneRotation(rig.calfL, baseQuats, -liftL * 0.85 - 0.12, 0, 0);
    applyAdditiveBoneRotation(rig.footL, baseQuats, liftL * 0.42 - s * 0.22, 0, 0);
    applyAdditiveBoneRotation(rig.ballL, baseQuats, Math.max(0, s) * 0.35, 0, 0);

    applyAdditiveBoneRotation(rig.thighR, baseQuats, -s * 0.68, 0, -0.04);
    applyAdditiveBoneRotation(rig.calfR, baseQuats, -liftR * 0.85 - 0.12, 0, 0);
    applyAdditiveBoneRotation(rig.footR, baseQuats, liftR * 0.42 + s * 0.22, 0, 0);
    applyAdditiveBoneRotation(rig.ballR, baseQuats, Math.max(0, -s) * 0.35, 0, 0);

    // Épaules, bras, avant-bras et poignets en opposition de phase avec les jambes
    applyAdditiveBoneRotation(rig.clavicleL, baseQuats, 0, -s * 0.12, 0.06);
    applyAdditiveBoneRotation(rig.upperarmL, baseQuats, -s * 0.58, 0, 0.14);
    applyAdditiveBoneRotation(rig.lowerarmL, baseQuats, 0.32 + liftL * 0.42, 0, 0);
    applyAdditiveBoneRotation(rig.handL, baseQuats, -s * 0.2, 0, 0);

    applyAdditiveBoneRotation(rig.clavicleR, baseQuats, 0, s * 0.12, -0.06);
    applyAdditiveBoneRotation(rig.upperarmR, baseQuats, s * 0.62, 0, -0.14);
    applyAdditiveBoneRotation(rig.lowerarmR, baseQuats, 0.36 + liftR * 0.45, 0, 0);
    applyAdditiveBoneRotation(rig.handR, baseQuats, s * 0.25, 0, 0);
  } else {
    // Posture de garde nerveuse au repos : respiration thoracique, transfert de poids sur les hanches, coups d'œil furtifs et petits moulinets du gourdin
    const breath = Math.sin(time * 3.4 + seed);
    const weightShift = Math.sin(time * 1.7 + seed * 0.9);
    const headLook = Math.sin(time * 2.1 + seed * 1.7);
    const clubTwitch = Math.sin(time * 4.8 + seed * 2.3);

    applyAdditiveBoneRotation(rig.pelvis, baseQuats, 0.04, weightShift * 0.06, weightShift * 0.04);
    applyAdditiveBoneRotation(rig.spine1, baseQuats, 0.05 + breath * 0.03, -weightShift * 0.03, 0);
    applyAdditiveBoneRotation(rig.spine2, baseQuats, 0.06 + breath * 0.04, -weightShift * 0.04, 0);
    applyAdditiveBoneRotation(rig.spine3, baseQuats, 0.05 + breath * 0.04, 0, -weightShift * 0.03);
    applyAdditiveBoneRotation(rig.neck, baseQuats, -0.06, headLook * 0.1, 0);
    applyAdditiveBoneRotation(rig.head, baseQuats, -0.06 + breath * 0.04, headLook * 0.22, headLook * 0.06);

    applyAdditiveBoneRotation(rig.clavicleL, baseQuats, 0, 0, breath * 0.04);
    applyAdditiveBoneRotation(rig.upperarmL, baseQuats, breath * 0.07, 0.06, 0.12);
    applyAdditiveBoneRotation(rig.lowerarmL, baseQuats, 0.18 + breath * 0.06, 0, 0);
    applyAdditiveBoneRotation(rig.handL, baseQuats, 0, 0, 0);

    applyAdditiveBoneRotation(rig.clavicleR, baseQuats, 0, 0, -breath * 0.04);
    applyAdditiveBoneRotation(rig.upperarmR, baseQuats, -breath * 0.08 + clubTwitch * 0.05, -0.06, -0.12);
    applyAdditiveBoneRotation(rig.lowerarmR, baseQuats, 0.24 + clubTwitch * 0.08, 0, 0);
    applyAdditiveBoneRotation(rig.handR, baseQuats, clubTwitch * 0.14, 0, 0);

    // Genoux légèrement fléchis prêts à bondir
    applyAdditiveBoneRotation(rig.thighL, baseQuats, -0.14 + weightShift * 0.04, 0, 0.03);
    applyAdditiveBoneRotation(rig.calfL, baseQuats, 0.22 - weightShift * 0.05, 0, 0);
    applyAdditiveBoneRotation(rig.footL, baseQuats, -0.08, 0, 0);
    applyAdditiveBoneRotation(rig.ballL, baseQuats, 0, 0, 0);

    applyAdditiveBoneRotation(rig.thighR, baseQuats, -0.14 - weightShift * 0.04, 0, -0.03);
    applyAdditiveBoneRotation(rig.calfR, baseQuats, 0.22 + weightShift * 0.05, 0, 0);
    applyAdditiveBoneRotation(rig.footR, baseQuats, -0.08, 0, 0);
    applyAdditiveBoneRotation(rig.ballR, baseQuats, 0, 0, 0);
  }
}

// ============================================================================
// 3. LOUP — Squelette quadrupède 24 os (`THREE.SkinnedMesh`) à segmentation
// topologique stricte (0% étirement inter-membres, rotules internes fermées)
// & Contrôleur biomécanique ultra-fluide (amortissement continu + ressorts 3D)
// ============================================================================

export interface WolfSpring1D {
  pos: number;
  vel: number;
}

export interface WolfBoneEulerState {
  rx: number;
  ry: number;
  rz: number;
}

export interface WolfDynamicsState {
  initialized: boolean;
  lastTime: number;
  lastState: string;
  stateElapsed: number;
  gaitPhase: number;
  readonly rootOffset: { x: number; y: number; z: number };
  readonly jawSpring: WolfSpring1D;
  readonly tailYawSpring: WolfSpring1D;
  readonly tailPitchSpring: WolfSpring1D;
  readonly earSpringL: WolfSpring1D;
  readonly earSpringR: WolfSpring1D;
  readonly chestRecoilSpring: WolfSpring1D;
  readonly boneEulers: Map<THREE.Object3D, WolfBoneEulerState>;
}

export interface WolfSegmentedRig {
  readonly root: THREE.Bone;
  readonly pelvis: THREE.Bone;
  readonly spine: THREE.Bone;
  readonly chest: THREE.Bone;
  readonly neck: THREE.Bone;
  readonly head: THREE.Bone;
  readonly tail1: THREE.Bone;
  readonly tail2: THREE.Bone;
  readonly tail3: THREE.Bone;
  readonly legFLUpper: THREE.Bone;
  readonly legFLLower: THREE.Bone;
  readonly footFL: THREE.Bone;
  readonly legFRUpper: THREE.Bone;
  readonly legFRLower: THREE.Bone;
  readonly footFR: THREE.Bone;
  readonly legBLUpper: THREE.Bone;
  readonly legBLLower: THREE.Bone;
  readonly footBL: THREE.Bone;
  readonly legBRUpper: THREE.Bone;
  readonly legBRLower: THREE.Bone;
  readonly footBR: THREE.Bone;
  readonly jaw: THREE.Bone;
  readonly earL: THREE.Bone;
  readonly earR: THREE.Bone;
  readonly baseQuats: Map<THREE.Object3D, THREE.Quaternion>;
  readonly baseRootPos: THREE.Vector3;
  readonly rigHeight: number;
  readonly dynamics: WolfDynamicsState;
}

/**
 * Classifie un centroïde 3D normalisé `(cx, cy, cz)` du loup dans l'un des 23 segments
 * anatomiques indépendants (`1..23`, `0` étant `wolf_root`) :
 * - 1: pelvis, 2: spine, 3: chest, 4: neck, 5: head
 * - 6: tail1, 7: tail2, 16: tail3
 * - 8: legFLUpper, 9: legFLLower, 17: footFL
 * - 10: legFRUpper, 11: legFRLower, 18: footFR
 * - 12: legBLUpper, 13: legBLLower, 19: footBL
 * - 14: legBRUpper, 15: legBRLower, 20: footBR
 * - 21: jaw (mâchoire inférieure articulée), 22: earL, 23: earR
 */
function classifyWolfAnatomicalSegment(cx: number, cy: number, cz: number): number {
  // 1. Oreilles gauche (+X, #22) et droite (-X, #23)
  if (cy > 0.875 && cz > 0.22 && cz < 0.44 && Math.abs(cx) > 0.025) {
    return cx >= 0 ? 22 : 23;
  }

  // 2. Mâchoire inférieure / mandibule (#21)
  if (cz > 0.39 && cy >= 0.62 && cy < 0.725) {
    return 21;
  }

  // 3. Crâne & museau supérieur (#5) et Encolure (#4)
  if (cz > 0.34 && cy >= 0.62) return 5;
  if (cz > 0.16 && cy >= 0.56) return 4;

  // 4. Queue articulée en 3 segments (#6 base, #7 milieu, #16 pointe)
  // Strictement isolée au-dessus/derrière les jarrets arrière (cy >= 0.44 ou cz < -0.66)
  if ((cz < -0.58 && cy >= 0.44) || cz < -0.66) {
    if (cz < -1.1) return 16;
    if (cz < -0.84) return 7;
    return 6;
  }

  // 5. Quatre membres locomotrices à 3 segments chacun (épaule/cuisse -> avant-bras/jarret -> patte/griffes)
  // Séparation avant/arrière exacte au creux abdominal (cz = -0.18) et gauche/droite à X = 0
  if (cy < 0.475) {
    const isFront = cz >= -0.18;
    const isLeft = cx >= 0;
    if (isFront) {
      if (cy < 0.095) return isLeft ? 17 : 18;
      if (cy < 0.25) return isLeft ? 9 : 11;
      return isLeft ? 8 : 10;
    } else {
      if (cy < 0.095) return isLeft ? 19 : 20;
      if (cy < 0.27) return isLeft ? 13 : 15;
      return isLeft ? 12 : 14;
    }
  }

  // 6. Chaîne vertébrale : Bassin (#1), Lombaires (#2), Cage thoracique (#3)
  if (cz < -0.26) return 1;
  if (cz < 0.02) return 2;
  return 3;
}

/**
 * Découpe topologiquement le maillage du Loup (`enemy_wolf_new.glb`) en 23 segments anatomiques :
 * - Duplique les sommets aux frontières de segments (`skinWeight = 1.0` strict par segment -> 0% étirement).
 * - Génère des dômes de rotules internes (`ball-and-socket joint caps`) sur chaque coupe pour garantir
 *   zéro trou visuel même lors des torsions extrêmes de morsure, d'accroupissement et de galop.
 */
function buildSegmentedWolfGeometry(
  srcGeom: THREE.BufferGeometry,
  H: number,
): THREE.BufferGeometry {
  const posAttr = srcGeom.getAttribute('position');
  const normAttr = srcGeom.getAttribute('normal');
  const uvAttr = srcGeom.getAttribute('uv');
  const indexAttr = srcGeom.getIndex();

  const srcVCount = posAttr.count;
  const idxArray = indexAttr
    ? indexAttr.array
    : Uint32Array.from({ length: srcVCount }, (_, i) => i);
  const triCount = Math.floor(idxArray.length / 3);

  const NUM_SEGS = 24;
  const triSeg = new Uint8Array(triCount);
  const segCentroidX = new Float64Array(NUM_SEGS);
  const segCentroidY = new Float64Array(NUM_SEGS);
  const segCentroidZ = new Float64Array(NUM_SEGS);
  const segTriCounts = new Int32Array(NUM_SEGS);

  for (let t = 0; t < triCount; t++) {
    const a = idxArray[t * 3];
    const b = idxArray[t * 3 + 1];
    const c = idxArray[t * 3 + 2];

    const cx = (posAttr.getX(a) + posAttr.getX(b) + posAttr.getX(c)) / (3 * H);
    const cy = (posAttr.getY(a) + posAttr.getY(b) + posAttr.getY(c)) / (3 * H);
    const cz = (posAttr.getZ(a) + posAttr.getZ(b) + posAttr.getZ(c)) / (3 * H);

    const s = classifyWolfAnatomicalSegment(cx, cy, cz);
    triSeg[t] = s;
    segCentroidX[s] += cx * H;
    segCentroidY[s] += cy * H;
    segCentroidZ[s] += cz * H;
    segTriCounts[s] += 1;
  }

  for (let s = 1; s < NUM_SEGS; s++) {
    if (segTriCounts[s] > 0) {
      const inv = 1 / segTriCounts[s];
      segCentroidX[s] *= inv;
      segCentroidY[s] *= inv;
      segCentroidZ[s] *= inv;
    }
  }

  // Soudure spatiale virtuelle sans allocation de chaînes (clé entière 45 bits)
  const weldMap = new Map<number, number>();
  const vCluster = new Int32Array(srcVCount);
  let clusterCount = 0;
  const invH2500 = 2500 / H;
  for (let i = 0; i < srcVCount; i++) {
    const qx = (Math.round(posAttr.getX(i) * invH2500) + 16384) & 0x7fff;
    const qy = (Math.round(posAttr.getY(i) * invH2500) + 16384) & 0x7fff;
    const qz = (Math.round(posAttr.getZ(i) * invH2500) + 16384) & 0x7fff;
    const key = qx * 1073741824 + (qy << 15) + qz;
    let cid = weldMap.get(key);
    if (cid === undefined) {
      cid = clusterCount++;
      weldMap.set(key, cid);
    }
    vCluster[i] = cid;
  }

  // Graphe d'adjacence des demi-arêtes en tableaux typés plats (zéro chaîne, zéro objet par arête)
  const totalHalfEdges = triCount * 3;
  const heU = new Int32Array(totalHalfEdges);
  const heV = new Int32Array(totalHalfEdges);
  const nextHalfEdge = new Int32Array(totalHalfEdges).fill(-1);
  const headEdgeMap = new Map<number, number>();

  for (let t = 0; t < triCount; t++) {
    const base = t * 3;
    const i0 = idxArray[base];
    const i1 = idxArray[base + 1];
    const i2 = idxArray[base + 2];

    for (let e = 0; e < 3; e++) {
      const u = e === 0 ? i0 : e === 1 ? i1 : i2;
      const v = e === 0 ? i1 : e === 1 ? i2 : i0;
      const cu = vCluster[u];
      const cv = vCluster[v];
      if (cu === cv) continue;
      const heIdx = base + e;
      heU[heIdx] = u;
      heV[heIdx] = v;
      const eKey = cu < cv ? cu * 65536 + cv : cv * 65536 + cu;
      const prevHead = headEdgeMap.get(eKey);
      if (prevHead !== undefined) {
        nextHalfEdge[heIdx] = prevHead;
      }
      headEdgeMap.set(eKey, heIdx);
    }
  }

  const cutInterfaces = new Map<number, Array<{ u: number; v: number }>>();
  for (const headHe of headEdgeMap.values()) {
    const secondHe = nextHalfEdge[headHe];
    if (secondHe === -1) continue;
    const firstSeg = triSeg[(headHe / 3) | 0];
    let hasDiff = false;
    for (let cur = secondHe; cur !== -1; cur = nextHalfEdge[cur]) {
      if (triSeg[(cur / 3) | 0] !== firstSeg) {
        hasDiff = true;
        break;
      }
    }
    if (!hasDiff) continue;

    for (let curA = headHe; curA !== -1; curA = nextHalfEdge[curA]) {
      const segA = triSeg[(curA / 3) | 0];
      let neighborSeg = 0;
      for (let curB = headHe; curB !== -1; curB = nextHalfEdge[curB]) {
        const segB = triSeg[(curB / 3) | 0];
        if (segB !== segA) {
          neighborSeg = segB;
          break;
        }
      }
      if (neighborSeg === 0) continue;
      const interfaceKey = segA * 32 + neighborSeg;
      let edges = cutInterfaces.get(interfaceKey);
      if (!edges) {
        edges = [];
        cutInterfaces.set(interfaceKey, edges);
      }
      edges.push({ u: heU[curA], v: heV[curA] });
    }
  }

  const outPos: number[] = [];
  const outNorm: number[] = [];
  const outUv: number[] = [];
  const outSkinIdx: number[] = [];
  const outSkinW: number[] = [];
  const outIndices: number[] = [];

  const splitVertexLookup = new Int32Array(srcVCount * 32).fill(-1);

  const getOrCreateSegmentVertex = (origIdx: number, seg: number): number => {
    const key = origIdx * 32 + seg;
    const existing = splitVertexLookup[key];
    if (existing !== -1) return existing;

    const newIdx = outPos.length / 3;
    splitVertexLookup[key] = newIdx;

    outPos.push(posAttr.getX(origIdx), posAttr.getY(origIdx), posAttr.getZ(origIdx));
    if (normAttr) {
      outNorm.push(normAttr.getX(origIdx), normAttr.getY(origIdx), normAttr.getZ(origIdx));
    } else {
      outNorm.push(0, 1, 0);
    }
    if (uvAttr) {
      outUv.push(uvAttr.getX(origIdx), uvAttr.getY(origIdx));
    } else {
      outUv.push(0.5, 0.5);
    }

    outSkinIdx.push(seg, 0, 0, 0);
    outSkinW.push(1, 0, 0, 0);
    return newIdx;
  };

  for (let t = 0; t < triCount; t++) {
    const s = triSeg[t];
    const a = getOrCreateSegmentVertex(idxArray[t * 3], s);
    const b = getOrCreateSegmentVertex(idxArray[t * 3 + 1], s);
    const c = getOrCreateSegmentVertex(idxArray[t * 3 + 2], s);
    outIndices.push(a, b, c);
  }

  // Capsules de rotules sphériques (ball-and-socket joint caps) à chaque coupe inter-segment
  for (const [interfaceKey, edges] of cutInterfaces.entries()) {
    if (edges.length < 2) continue;
    const seg = Math.floor(interfaceKey / 32);

    let sumX = 0,
      sumY = 0,
      sumZ = 0;
    let sumU = 0,
      sumV = 0;
    const count = edges.length * 2;

    for (let i = 0; i < edges.length; i++) {
      const { u, v } = edges[i];
      sumX += posAttr.getX(u) + posAttr.getX(v);
      sumY += posAttr.getY(u) + posAttr.getY(v);
      sumZ += posAttr.getZ(u) + posAttr.getZ(v);
      if (uvAttr) {
        sumU += uvAttr.getX(u) + uvAttr.getX(v);
        sumV += uvAttr.getY(u) + uvAttr.getY(v);
      }
    }

    const meanX = sumX / count;
    const meanY = sumY / count;
    const meanZ = sumZ / count;
    const meanU = uvAttr ? sumU / count : 0.5;
    const meanV = uvAttr ? sumV / count : 0.5;

    let dirX = meanX - segCentroidX[seg];
    let dirY = meanY - segCentroidY[seg];
    let dirZ = meanZ - segCentroidZ[seg];
    const dirLen = Math.hypot(dirX, dirY, dirZ);
    if (dirLen > 1e-5) {
      dirX /= dirLen;
      dirY /= dirLen;
      dirZ /= dirLen;
    } else {
      dirY = 1;
    }

    const domeInset = 0.006 * H;
    const capIdx = outPos.length / 3;
    outPos.push(meanX + dirX * domeInset, meanY + dirY * domeInset, meanZ + dirZ * domeInset);
    outNorm.push(dirX, dirY, dirZ);
    outUv.push(meanU, meanV);
    outSkinIdx.push(seg, 0, 0, 0);
    outSkinW.push(1, 0, 0, 0);

    for (let i = 0; i < edges.length; i++) {
      const uSplit = getOrCreateSegmentVertex(edges[i].u, seg);
      const vSplit = getOrCreateSegmentVertex(edges[i].v, seg);
      outIndices.push(vSplit, uSplit, capIdx);
    }
  }

  const segmentedGeom = new THREE.BufferGeometry();
  segmentedGeom.setAttribute('position', new THREE.Float32BufferAttribute(outPos, 3));
  segmentedGeom.setAttribute('normal', new THREE.Float32BufferAttribute(outNorm, 3));
  segmentedGeom.setAttribute('uv', new THREE.Float32BufferAttribute(outUv, 2));
  segmentedGeom.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(outSkinIdx, 4));
  segmentedGeom.setAttribute('skinWeight', new THREE.Float32BufferAttribute(outSkinW, 4));

  if (outPos.length / 3 > 65535) {
    segmentedGeom.setIndex(new THREE.Uint32BufferAttribute(outIndices, 1));
  } else {
    segmentedGeom.setIndex(new THREE.Uint16BufferAttribute(outIndices, 1));
  }
  segmentedGeom.computeBoundingBox();
  segmentedGeom.computeBoundingSphere();
  return segmentedGeom;
}

/**
 * Convertit le maillage statique du Loup (`enemy_wolf_new.glb`) en un véritable `THREE.SkinnedMesh`
 * doté d'une hiérarchie biomécanique de 24 os (colonne vertébrale, cou, tête, mâchoire articulée,
 * oreilles gauche/droite, queue à 3 segments, et 4 pattes à 3 segments chacune avec coussinets/griffes)
 * et d'une segmentation topologique à rotules fermées (0 bug visuel, 0 étirement de polygone).
 */
export function attachProceduralWolfRig(sceneRoot: THREE.Group): void {
  let targetMesh: THREE.Mesh | null = null;
  sceneRoot.traverse((obj) => {
    const m = obj as THREE.Mesh;
    if (m.isMesh && !(m as THREE.SkinnedMesh).isSkinnedMesh && m.geometry) {
      targetMesh = m;
    }
  });
  if (!targetMesh) return;

  const mesh = targetMesh as THREE.Mesh;
  sceneRoot.updateMatrixWorld(true);

  const rawGeom = mesh.geometry.clone();
  rawGeom.applyMatrix4(mesh.matrixWorld);
  rawGeom.computeBoundingBox();
  const box = rawGeom.boundingBox;
  if (!box || box.isEmpty()) return;

  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  if (size.y < 1e-4) return;

  // Recentre la géométrie directement sur ses 4 pattes (Ymin = 0, X centré, Z centré sur le torse)
  const torsoCenterZ = center.z + size.z * 0.2;
  rawGeom.translate(-center.x, -box.min.y, -torsoCenterZ);
  rawGeom.computeBoundingBox();

  const H = size.y;
  const geom = buildSegmentedWolfGeometry(rawGeom, H);

  // Création des 24 os aux pivots anatomiques exacts mesurés sur `enemy_wolf_new.glb` :
  // 0: root (0, 0.58H, -0.10H)
  const bRoot = new THREE.Bone();
  bRoot.name = 'wolf_root';
  bRoot.position.set(0, 0.58 * H, -0.1 * H);

  // 1: pelvis (monde: Y=0.60H, Z=-0.40H)
  const bPelvis = new THREE.Bone();
  bPelvis.name = 'wolf_pelvis';
  bPelvis.position.set(0, 0.02 * H, -0.3 * H);
  bRoot.add(bPelvis);

  // 6: tail1 (monde: Y=0.65H, Z=-0.60H), 7: tail2 (Z=-0.84H), 16: tail3 (Z=-1.10H)
  const bTail1 = new THREE.Bone();
  bTail1.name = 'wolf_tail_1';
  bTail1.position.set(0, 0.05 * H, -0.2 * H);
  bPelvis.add(bTail1);

  const bTail2 = new THREE.Bone();
  bTail2.name = 'wolf_tail_2';
  bTail2.position.set(0, 0.01 * H, -0.24 * H);
  bTail1.add(bTail2);

  const bTail3 = new THREE.Bone();
  bTail3.name = 'wolf_tail_3';
  bTail3.position.set(0, 0.0, -0.26 * H);
  bTail2.add(bTail3);

  // 2: spine (monde: Y=0.62H, Z=-0.12H)
  const bSpine = new THREE.Bone();
  bSpine.name = 'wolf_spine';
  bSpine.position.set(0, 0.04 * H, -0.02 * H);
  bRoot.add(bSpine);

  // 3: chest (monde: Y=0.64H, Z=+0.08H)
  const bChest = new THREE.Bone();
  bChest.name = 'wolf_chest';
  bChest.position.set(0, 0.02 * H, 0.2 * H);
  bSpine.add(bChest);

  // 4: neck (monde: Y=0.71H, Z=+0.22H)
  const bNeck = new THREE.Bone();
  bNeck.name = 'wolf_neck';
  bNeck.position.set(0, 0.07 * H, 0.14 * H);
  bChest.add(bNeck);

  // 5: head (monde: Y=0.77H, Z=+0.34H)
  const bHead = new THREE.Bone();
  bHead.name = 'wolf_head';
  bHead.position.set(0, 0.06 * H, 0.12 * H);
  bNeck.add(bHead);

  // 21: jaw / mandibule inférieure (monde: Y=0.72H, Z=+0.39H)
  const bJaw = new THREE.Bone();
  bJaw.name = 'wolf_jaw';
  bJaw.position.set(0, -0.05 * H, 0.05 * H);
  bHead.add(bJaw);

  // 22: earL & 23: earR (monde: X=±0.065H, Y=0.88H, Z=+0.32H)
  const bEarL = new THREE.Bone();
  bEarL.name = 'wolf_ear_l';
  bEarL.position.set(0.065 * H, 0.11 * H, -0.02 * H);
  bHead.add(bEarL);

  const bEarR = new THREE.Bone();
  bEarR.name = 'wolf_ear_r';
  bEarR.position.set(-0.065 * H, 0.11 * H, -0.02 * H);
  bHead.add(bEarR);

  // Pattes avant attachées au thorax (bChest monde: Y=0.64H, Z=+0.08H)
  // Épaule monde: X=±0.10H, Y=0.46H, Z=+0.02H -> local à bChest: (±0.10H, -0.18H, -0.06H)
  // Coude/carpe monde: Y=0.25H, Z=+0.01H -> local à upper: (0, -0.21H, -0.01H)
  // Cheville/patte avant monde: Y=0.09H, Z=+0.06H -> local à lower: (0, -0.16H, +0.05H)
  const bLegFLU = new THREE.Bone();
  bLegFLU.name = 'wolf_leg_fl_upper';
  bLegFLU.position.set(0.1 * H, -0.18 * H, -0.06 * H);
  bChest.add(bLegFLU);

  const bLegFLL = new THREE.Bone();
  bLegFLL.name = 'wolf_leg_fl_lower';
  bLegFLL.position.set(0, -0.21 * H, -0.01 * H);
  bLegFLU.add(bLegFLL);

  const bFootFL = new THREE.Bone();
  bFootFL.name = 'wolf_foot_fl';
  bFootFL.position.set(0, -0.16 * H, 0.05 * H);
  bLegFLL.add(bFootFL);

  const bLegFRU = new THREE.Bone();
  bLegFRU.name = 'wolf_leg_fr_upper';
  bLegFRU.position.set(-0.1 * H, -0.18 * H, -0.06 * H);
  bChest.add(bLegFRU);

  const bLegFRL = new THREE.Bone();
  bLegFRL.name = 'wolf_leg_fr_lower';
  bLegFRL.position.set(0, -0.21 * H, -0.01 * H);
  bLegFRU.add(bLegFRL);

  const bFootFR = new THREE.Bone();
  bFootFR.name = 'wolf_foot_fr';
  bFootFR.position.set(0, -0.16 * H, 0.05 * H);
  bLegFRL.add(bFootFR);

  // Pattes arrière attachées au bassin (bPelvis monde: Y=0.60H, Z=-0.40H)
  // Hanche monde: X=±0.105H, Y=0.46H, Z=-0.42H -> local à bPelvis: (±0.105H, -0.14H, -0.02H)
  // Jarret monde: Y=0.26H, Z=-0.51H -> local à upper: (0, -0.20H, -0.09H)
  // Patte arrière monde: Y=0.085H, Z=-0.44H -> local à lower: (0, -0.175H, +0.07H)
  const bLegBLU = new THREE.Bone();
  bLegBLU.name = 'wolf_leg_bl_upper';
  bLegBLU.position.set(0.105 * H, -0.14 * H, -0.02 * H);
  bPelvis.add(bLegBLU);

  const bLegBLL = new THREE.Bone();
  bLegBLL.name = 'wolf_leg_bl_lower';
  bLegBLL.position.set(0, -0.2 * H, -0.09 * H);
  bLegBLU.add(bLegBLL);

  const bFootBL = new THREE.Bone();
  bFootBL.name = 'wolf_foot_bl';
  bFootBL.position.set(0, -0.175 * H, 0.07 * H);
  bLegBLL.add(bFootBL);

  const bLegBRU = new THREE.Bone();
  bLegBRU.name = 'wolf_leg_br_upper';
  bLegBRU.position.set(-0.105 * H, -0.14 * H, -0.02 * H);
  bPelvis.add(bLegBRU);

  const bLegBRL = new THREE.Bone();
  bLegBRL.name = 'wolf_leg_br_lower';
  bLegBRL.position.set(0, -0.2 * H, -0.09 * H);
  bLegBRU.add(bLegBRL);

  const bFootBR = new THREE.Bone();
  bFootBR.name = 'wolf_foot_br';
  bFootBR.position.set(0, -0.175 * H, 0.07 * H);
  bLegBRL.add(bFootBR);

  const bones: THREE.Bone[] = [
    bRoot, // 0
    bPelvis, // 1
    bSpine, // 2
    bChest, // 3
    bNeck, // 4
    bHead, // 5
    bTail1, // 6
    bTail2, // 7
    bLegFLU, // 8
    bLegFLL, // 9
    bLegFRU, // 10
    bLegFRL, // 11
    bLegBLU, // 12
    bLegBLL, // 13
    bLegBRU, // 14
    bLegBRL, // 15
    bTail3, // 16
    bFootFL, // 17
    bFootFR, // 18
    bFootBL, // 19
    bFootBR, // 20
    bJaw, // 21
    bEarL, // 22
    bEarR, // 23
  ];

  // Matériau DoubleSide pour que les rotules internes et l'intérieur de la gueule soient toujours opaques
  if (Array.isArray(mesh.material)) {
    for (const mat of mesh.material) {
      if (mat) mat.side = THREE.DoubleSide;
    }
  } else if (mesh.material) {
    mesh.material.side = THREE.DoubleSide;
  }

  const skinnedMesh = new THREE.SkinnedMesh(geom, mesh.material);
  skinnedMesh.name = 'Wolf_SkinnedMesh';
  skinnedMesh.castShadow = mesh.castShadow;
  skinnedMesh.receiveShadow = mesh.receiveShadow;
  skinnedMesh.frustumCulled = false;

  skinnedMesh.add(bRoot);
  const skeleton = new THREE.Skeleton(bones);
  skinnedMesh.bind(skeleton);

  sceneRoot.clear();
  sceneRoot.position.set(0, 0, 0);
  sceneRoot.rotation.set(0, 0, 0);
  sceneRoot.scale.set(1, 1, 1);
  sceneRoot.add(skinnedMesh);
  sceneRoot.updateMatrixWorld(true);
}

export function extractWolfSegmentedRig(modelRoot: THREE.Object3D): WolfSegmentedRig | null {
  const baseQuats = new Map<THREE.Object3D, THREE.Quaternion>();
  const boneEulers = new Map<THREE.Object3D, WolfBoneEulerState>();
  const grab = (name: string): THREE.Bone | null => {
    const b = (modelRoot.getObjectByName(name) as THREE.Bone | undefined) ?? null;
    if (b) {
      baseQuats.set(b, b.quaternion.clone());
      boneEulers.set(b, { rx: 0, ry: 0, rz: 0 });
    }
    return b;
  };
  const root = grab('wolf_root');
  const pelvis = grab('wolf_pelvis');
  const spine = grab('wolf_spine');
  const chest = grab('wolf_chest');
  const neck = grab('wolf_neck');
  const head = grab('wolf_head');
  const tail1 = grab('wolf_tail_1');
  const tail2 = grab('wolf_tail_2');
  const tail3 = grab('wolf_tail_3');
  const legFLUpper = grab('wolf_leg_fl_upper');
  const legFLLower = grab('wolf_leg_fl_lower');
  const footFL = grab('wolf_foot_fl');
  const legFRUpper = grab('wolf_leg_fr_upper');
  const legFRLower = grab('wolf_leg_fr_lower');
  const footFR = grab('wolf_foot_fr');
  const legBLUpper = grab('wolf_leg_bl_upper');
  const legBLLower = grab('wolf_leg_bl_lower');
  const footBL = grab('wolf_foot_bl');
  const legBRUpper = grab('wolf_leg_br_upper');
  const legBRLower = grab('wolf_leg_br_lower');
  const footBR = grab('wolf_foot_br');
  const jaw = grab('wolf_jaw');
  const earL = grab('wolf_ear_l');
  const earR = grab('wolf_ear_r');

  if (
    !root ||
    !pelvis ||
    !spine ||
    !chest ||
    !head ||
    !legFLUpper ||
    !legFLLower ||
    !legBLUpper ||
    !legBLLower
  ) {
    return null;
  }

  const baseRootPos = root.position.clone();
  const rigHeight = Math.max(0.01, baseRootPos.y / 0.58);

  return {
    root,
    pelvis,
    spine,
    chest,
    neck: neck ?? head,
    head,
    tail1: tail1 ?? pelvis,
    tail2: tail2 ?? pelvis,
    tail3: tail3 ?? tail2 ?? pelvis,
    legFLUpper,
    legFLLower,
    footFL: footFL ?? legFLLower,
    legFRUpper: legFRUpper ?? legFLUpper,
    legFRLower: legFRLower ?? legFLLower,
    footFR: footFR ?? legFRLower ?? legFLLower,
    legBLUpper,
    legBLLower,
    footBL: footBL ?? legBLLower,
    legBRUpper: legBRUpper ?? legBLUpper,
    legBRLower: legBRLower ?? legBLLower,
    footBR: footBR ?? legBRLower ?? legBLLower,
    jaw: jaw ?? head,
    earL: earL ?? head,
    earR: earR ?? head,
    baseQuats,
    baseRootPos,
    rigHeight,
    dynamics: {
      initialized: false,
      lastTime: 0,
      lastState: '',
      stateElapsed: 0,
      gaitPhase: 0,
      rootOffset: { x: 0, y: 0, z: 0 },
      jawSpring: { pos: 0, vel: 0 },
      tailYawSpring: { pos: 0, vel: 0 },
      tailPitchSpring: { pos: 0, vel: 0 },
      earSpringL: { pos: 0, vel: 0 },
      earSpringR: { pos: 0, vel: 0 },
      chestRecoilSpring: { pos: 0, vel: 0 },
      boneEulers,
    },
  };
}

function stepWolfSpring1D(
  spring: WolfSpring1D,
  target: number,
  stiffness: number,
  damping: number,
  dt: number,
): number {
  const force = (target - spring.pos) * stiffness;
  spring.vel = (spring.vel + force * dt) * Math.exp(-damping * dt);
  spring.pos += spring.vel * dt;
  return spring.pos;
}

function applyDampedWolfBone(
  bone: THREE.Object3D | null | undefined,
  rig: WolfSegmentedRig,
  targetRx: number,
  targetRy: number,
  targetRz: number,
  blendAlpha: number,
): void {
  if (!bone) return;
  const st = rig.dynamics.boneEulers.get(bone);
  if (st) {
    st.rx += (targetRx - st.rx) * blendAlpha;
    st.ry += (targetRy - st.ry) * blendAlpha;
    st.rz += (targetRz - st.rz) * blendAlpha;
    applyAdditiveBoneRotation(bone, rig.baseQuats, st.rx, st.ry, st.rz);
  } else {
    applyAdditiveBoneRotation(bone, rig.baseQuats, targetRx, targetRy, targetRz);
  }
}

/**
 * Contrôleur biomécanique quadrupède hyper-réaliste du Loup (`thorn_wolf` & `boss_sand_sphinx`) :
 * - Transitions amorties C1/C2 entre tous les états (0 saut d'angle lors des changements d'état).
 * - Cinématique à 3 segments par membre (Épaule/Hanche -> Coude/Jarret -> Patte/Coussinets digitigrades)
 *   maintenant un ancrage au sol naturel à l'appui et une flexion réaliste des griffes en phase aérienne.
 * - Attaque chorégraphiée en phases anatomiques précises :
 *   1. `windup` (Affût & Mise sous tension) : abaissement progressif du garrot, recul du bassin,
 *      pattes arrière comprimées sous le ventre, oreilles plaquées en arrière, tremblement d'adrénaline
 *      thoracique et grondement de la mâchoire inférieure (`wolf_jaw`).
 *   2. `recover` (Bond explosif, Morsure féroce, Coup de griffes & Amorti de réception) :
 *      - Phase A (0..26%) : triple extension explosive des pattes arrière, cabré d'appel, gueule
 *        grande ouverte (`jaw` à +0.72 rad) et griffes avant projetées vers la gorge.
 *      - Phase B (26..58%) : claquement féroce des mâchoires (`jaw` se referme violemment avec
 *        secousse latérale de déchirement du cou et de la tête) + griffade descendante des pattes avant.
 *      - Phase C (58..100%) : réception amortie sur les pattes avant (flexion élastique coudes/poignets
 *        et rebond du thorax).
 */
export function updateWolfSegmentedRig(
  rig: WolfSegmentedRig,
  state: string,
  time: number,
  seed: number,
  moveSpeed: number,
  stateTimer = 0,
  activePatternId?: string,
): void {
  const { dynamics, rigHeight: H, baseRootPos } = rig;

  let rawDt = dynamics.initialized ? time - dynamics.lastTime : 0;
  const isDiscontinuousJump = !dynamics.initialized || rawDt < 0 || rawDt > 0.25;
  const dt = isDiscontinuousJump ? 0.016 : Math.max(0.001, rawDt);
  dynamics.lastTime = time;

  if (state !== dynamics.lastState || isDiscontinuousJump) {
    if (state !== dynamics.lastState) {
      dynamics.stateElapsed = 0;
      // Impulsions physiques aux transitions d'état pour un ressenti vivant
      if (state === 'windup') {
        dynamics.earSpringL.vel -= 3.5;
        dynamics.earSpringR.vel -= 3.5;
        dynamics.tailPitchSpring.vel += 2.8;
      } else if (state === 'recover') {
        dynamics.jawSpring.vel += 9.5;
        dynamics.chestRecoilSpring.vel += 4.2;
        dynamics.tailPitchSpring.vel -= 4.5;
      } else if (state === 'staggered') {
        dynamics.chestRecoilSpring.vel -= 6.5;
        dynamics.jawSpring.vel += 5.0;
      }
      dynamics.lastState = state;
    }
    if (!dynamics.initialized) {
      dynamics.gaitPhase = seed;
      dynamics.initialized = true;
    }
  } else {
    dynamics.stateElapsed += dt;
  }

  // Facteur de lissage exponentiel (instantané lors d'un saut d'horloge en test unitaire, ultra-fluide à 60/120fps)
  const blendAlpha = isDiscontinuousJump ? 1.0 : 1 - Math.exp(-22 * dt);

  // Cibles de pose par défaut (repos neutre)
  let rootDx = 0,
    rootDy = 0,
    rootDz = 0;
  let pelvisRx = 0,
    pelvisRy = 0,
    pelvisRz = 0;
  let spineRx = 0,
    spineRy = 0,
    spineRz = 0;
  let chestRx = 0,
    chestRy = 0,
    chestRz = 0;
  let neckRx = 0,
    neckRy = 0,
    neckRz = 0;
  let headRx = 0,
    headRy = 0,
    headRz = 0;
  let jawRx = 0,
    jawRy = 0;
  let earLRx = 0,
    earLRz = 0;
  let earRRx = 0,
    earRRz = 0;
  let tail1Rx = 0,
    tail1Ry = 0,
    tail1Rz = 0;
  let tail2Rx = 0,
    tail2Ry = 0,
    tail2Rz = 0;
  let tail3Rx = 0,
    tail3Ry = 0,
    tail3Rz = 0;

  let flUpperRx = 0,
    flUpperRz = 0,
    flLowerRx = 0,
    flFootRx = 0;
  let frUpperRx = 0,
    frUpperRz = 0,
    frLowerRx = 0,
    frFootRx = 0;
  let blUpperRx = 0,
    blUpperRz = 0,
    blLowerRx = 0,
    blFootRx = 0;
  let brUpperRx = 0,
    brUpperRz = 0,
    brLowerRx = 0,
    brFootRx = 0;

  if (state === 'windup') {
    // Progression de l'armement de l'attaque (0 -> 1 sur ~0.85s)
    const windupTotal = activePatternId === 'wolf_thorn_burst' ? 0.82 : 0.85;
    const progress =
      stateTimer > 0
        ? Math.max(0, Math.min(1, 1 - stateTimer / windupTotal))
        : Math.min(1, 0.45 + dynamics.stateElapsed * 1.15);
    const coil = smootherstepC2(0, 0.82, progress);
    // Tremblement musculaire haute fréquence qui s'intensifie juste avant la détente
    const adrenaline = (0.35 + 0.65 * coil) * Math.sin(time * 34 + seed);
    const snarlPulse = Math.sin(time * 24 + seed * 1.7);

    // Le centre de masse s'abaisse fortement et recule sur les jarrets arrière prêts à détendre
    rootDy = -0.145 * H * coil;
    rootDz = -0.095 * H * coil;

    // Colonne vertébrale bandée comme un arc : garrot écrasé au sol, croupe relevée et tendue
    pelvisRx = 0.22 * coil;
    pelvisRy = adrenaline * 0.025;
    spineRx = -0.24 * coil;
    chestRx = -0.26 * coil + adrenaline * 0.035;
    chestRy = -adrenaline * 0.03;

    // Cou relevé et tête braquée sur la proie avec léger roulis menaçant de prédateur
    neckRx = 0.28 * coil;
    neckRy = Math.sin(time * 5.5 + seed) * 0.06;
    headRx = 0.22 * coil + snarlPulse * 0.035;
    headRz = 0.09 * coil + Math.cos(time * 7 + seed) * 0.035;

    // Gueule entrouverte qui gronde en découvrant les crocs (+X ouvre la mandibule vers le bas)
    jawRx = (0.34 + Math.max(0, snarlPulse) * 0.16) * (0.4 + 0.6 * coil);
    jawRy = adrenaline * 0.03;

    // Oreilles couchées en arrière contre la nuque (posture d'agression lupine authentique)
    earLRx = -0.58 * coil + adrenaline * 0.04;
    earLRz = -0.26 * coil;
    earRRx = -0.58 * coil - adrenaline * 0.04;
    earRRz = 0.26 * coil;

    // Queue dressée et fouettante en 3 segments
    const tailWhip = Math.sin(time * 18 + seed);
    const tailWhip2 = Math.sin(time * 18 + seed - 0.75);
    const tailWhip3 = Math.sin(time * 18 + seed - 1.5);
    tail1Rx = 0.34 * coil;
    tail1Ry = tailWhip * 0.14;
    tail2Rx = 0.24 * coil;
    tail2Ry = tailWhip2 * 0.2;
    tail3Rx = 0.18 * coil;
    tail3Ry = tailWhip3 * 0.26;

    // Pattes avant : épaules fléchies vers l'arrière, coudes pliés vers l'avant, pattes (footFL/FR) à plat au sol
    // légèrement écartées pour stabiliser l'appui avant le bond
    flUpperRx = -0.52 * coil;
    flUpperRz = 0.07 * coil;
    flLowerRx = 0.82 * coil;
    flFootRx = -0.3 * coil; // Compensation exacte pour garder les coussinets ancrés au sol

    frUpperRx = -0.48 * coil;
    frUpperRz = -0.07 * coil;
    frLowerRx = 0.78 * coil;
    frFootRx = -0.3 * coil;

    // Pattes arrière : cuisses engagées sous le ventre, jarrets fortement comprimés, coussinets griffant le sol
    blUpperRx = 0.44 * coil;
    blUpperRz = 0.05 * coil;
    blLowerRx = -0.76 * coil;
    blFootRx = 0.32 * coil;

    brUpperRx = 0.44 * coil;
    brUpperRz = -0.05 * coil;
    brLowerRx = -0.76 * coil;
    brFootRx = 0.32 * coil;
  } else if (state === 'recover') {
    // Chorégraphie d'attaque en 3 phases fluides sur la durée de `recover` (~0.65s) :
    // - Si `stateTimer` est fourni par `enemyAI`, on suit la progression exacte de l'attaque.
    // - Sinon (ex: test isolé), on utilise une enveloppe cyclique/temporelle dynamique à haute énergie.
    const recoverTotal = activePatternId === 'wolf_thorn_burst' ? 0.58 : 0.65;
    const rawProg =
      stateTimer > 0
        ? Math.max(0, Math.min(1, 1 - stateTimer / recoverTotal))
        : (Math.sin(time * 18) * 0.5 + 0.5) * 0.48 + 0.12;

    if (activePatternId === 'wolf_thorn_burst') {
      // Attaque AoE d'épines : cabré sauvage puis claquement des pattes avant au sol avec hurlement
      const rearUp = Math.sin(Math.min(1, rawProg / 0.45) * Math.PI);
      const slam = smootherstepC2(0.35, 0.65, rawProg) * (1 - smootherstepC2(0.75, 1.0, rawProg));

      rootDy = (0.18 * rearUp - 0.11 * slam) * H;
      rootDz = 0.08 * slam * H;

      pelvisRx = -0.34 * rearUp + 0.16 * slam;
      spineRx = 0.28 * rearUp - 0.24 * slam;
      chestRx = 0.26 * rearUp - 0.28 * slam;
      neckRx = 0.32 * rearUp - 0.2 * slam;
      headRx = 0.35 * rearUp - 0.32 * slam;
      jawRx = 0.68 * rearUp + 0.25 * slam;

      earLRx = -0.65;
      earRRx = -0.65;
      tail1Rx = -0.35 * rearUp + 0.42 * slam;
      tail2Rx = -0.25 * rearUp + 0.32 * slam;
      tail3Rx = -0.2 * rearUp + 0.26 * slam;

      flUpperRx = -0.82 * rearUp + 0.25 * slam;
      flLowerRx = 0.45 * rearUp + 0.4 * slam;
      flFootRx = 0.35 * rearUp - 0.35 * slam;
      frUpperRx = -0.78 * rearUp + 0.25 * slam;
      frLowerRx = 0.42 * rearUp + 0.4 * slam;
      frFootRx = 0.35 * rearUp - 0.35 * slam;

      blUpperRx = 0.55 * rearUp - 0.18 * slam;
      blLowerRx = 0.22 * rearUp - 0.35 * slam;
      blFootRx = -0.25 * rearUp + 0.2 * slam;
      brUpperRx = 0.55 * rearUp - 0.18 * slam;
      brLowerRx = 0.22 * rearUp - 0.35 * slam;
      brFootRx = -0.25 * rearUp + 0.2 * slam;
    } else {
      // Bond prédateur (`thorn_lunge`) :
      // Phase 1 (0.00 -> 0.32) : Détente explosive en plein vol, gueule grande ouverte, pattes avant tendues
      // Phase 2 (0.28 -> 0.62) : Claquement féroce de la mâchoire (bite snap) + secousse latérale de déchirement + coup de griffes
      // Phase 3 (0.58 -> 1.00) : Amorti de réception au sol sur les pattes avant et reprise d'appui
      const launchEnv = Math.sin(Math.min(1, rawProg / 0.52) * Math.PI);
      const biteImpact = smootherstepC2(0.24, 0.38, rawProg) * (1 - smootherstepC2(0.62, 0.88, rawProg));
      const landCushion = smootherstepC2(0.52, 0.76, rawProg) * (1 - smootherstepC2(0.82, 1.0, rawProg));
      const tearShake = Math.sin(time * 42 + seed) * biteImpact;

      // Parabole aérienne du bond suivie de la compression d'atterrissage
      rootDy = (0.19 * launchEnv - 0.085 * landCushion) * H;
      rootDz = (0.14 * launchEnv + 0.06 * biteImpact - 0.04 * landCushion) * H;

      // Extension dorsale au décollage -> enroulement puissant au moment du coup de croc -> amorti
      pelvisRx = -0.32 * launchEnv + 0.16 * biteImpact;
      pelvisRy = -tearShake * 0.06;
      spineRx = 0.28 * launchEnv - 0.18 * biteImpact - 0.12 * landCushion;
      spineRy = tearShake * 0.09;
      chestRx = 0.24 * launchEnv - 0.22 * biteImpact - 0.16 * landCushion;
      chestRy = tearShake * 0.14;
      chestRz = tearShake * 0.08;

      // Cou projeté vers l'avant puis coup de fouet descendant et torsion latérale de morsure
      neckRx = -0.22 * launchEnv + 0.34 * biteImpact;
      neckRy = tearShake * 0.22;
      neckRz = -tearShake * 0.14;

      headRx = 0.24 * launchEnv - 0.42 * biteImpact;
      headRy = tearShake * 0.28;
      headRz = -0.08 * launchEnv + tearShake * 0.24;

      // Mâchoire : s'ouvre grand pendant l'envol (0.76 rad), puis claque brutalement à l'impact (-0.06 rad serré)
      const jawOpenPhase = Math.sin(Math.min(1, rawProg / 0.34) * Math.PI);
      jawRx = Math.max(-0.05, 0.76 * jawOpenPhase - 0.55 * biteImpact);
      jawRy = tearShake * 0.06;

      // Oreilles plaquées en arrière par la vitesse du bond
      earLRx = -0.64 * (launchEnv + 0.5 * biteImpact);
      earLRz = -0.22;
      earRRx = -0.64 * (launchEnv + 0.5 * biteImpact);
      earRRz = 0.22;

      // Queue tendue dans le sillage du saut pour équilibrer le moment cinétique
      tail1Rx = -0.34 * launchEnv + 0.22 * landCushion;
      tail1Ry = -tearShake * 0.18;
      tail2Rx = -0.28 * launchEnv + 0.26 * landCushion;
      tail2Ry = -tearShake * 0.25;
      tail3Rx = -0.22 * launchEnv + 0.28 * landCushion;
      tail3Ry = -tearShake * 0.32;

      // Pattes avant : projetées loin devant avec griffes déployées au décollage, puis griffade
      // rabattue asymétriquement pendant la morsure, puis flexion d'amorti à la réception
      flUpperRx = -0.82 * launchEnv + 0.28 * biteImpact - 0.36 * landCushion;
      flUpperRz = 0.12 * launchEnv - 0.06 * biteImpact;
      flLowerRx = 0.22 * launchEnv + 0.64 * biteImpact + 0.62 * landCushion;
      flFootRx = 0.38 * launchEnv - 0.45 * biteImpact - 0.26 * landCushion;

      frUpperRx = -0.74 * launchEnv + 0.42 * biteImpact - 0.34 * landCushion;
      frUpperRz = -0.12 * launchEnv + 0.06 * biteImpact;
      frLowerRx = 0.26 * launchEnv + 0.52 * biteImpact + 0.6 * landCushion;
      frFootRx = 0.35 * launchEnv - 0.42 * biteImpact - 0.26 * landCushion;

      // Pattes arrière : triple extension complète vers l'arrière (+X) au bond, puis rappel sous le bassin
      blUpperRx = 0.74 * launchEnv + 0.24 * biteImpact - 0.22 * landCushion;
      blLowerRx = 0.28 * launchEnv - 0.48 * landCushion;
      blFootRx = 0.44 * launchEnv - 0.22 * landCushion;

      brUpperRx = 0.74 * launchEnv + 0.24 * biteImpact - 0.22 * landCushion;
      brLowerRx = 0.28 * launchEnv - 0.48 * landCushion;
      brFootRx = 0.44 * launchEnv - 0.22 * landCushion;
    }
  } else if (state === 'staggered') {
    // Onde de choc et recul déséquilibré : tête rejetée, mâchoire ouverte sous le choc, pattes qui flanchent
    const flinch = Math.sin(time * 24 + seed);
    const flinchCos = Math.cos(time * 24 + seed);
    const decay = Math.exp(-dynamics.stateElapsed * 1.6);

    rootDy = -0.075 * H;
    rootDz = -0.065 * H * decay;

    pelvisRx = 0.14;
    pelvisRz = flinch * 0.07;
    spineRx = -0.18;
    spineRy = flinch * 0.16;
    chestRx = -0.22;
    chestRy = -flinch * 0.16;
    chestRz = flinch * 0.13;

    neckRx = -0.24;
    neckRy = flinch * 0.22;
    headRx = -0.34 + flinchCos * 0.12;
    headRy = flinch * 0.26;
    headRz = -flinch * 0.16;

    jawRx = 0.42 + Math.abs(flinch) * 0.18;
    earLRx = -0.48;
    earLRz = -0.32 + flinch * 0.12;
    earRRx = -0.48;
    earRRz = 0.32 - flinch * 0.12;

    tail1Rx = -0.42;
    tail1Ry = flinch * 0.22;
    tail2Rx = -0.32;
    tail2Ry = flinchCos * 0.28;
    tail3Rx = -0.24;
    tail3Ry = -flinch * 0.32;

    // Pattes fléchies encaissant le recul
    flUpperRx = -0.32 + flinch * 0.1;
    flUpperRz = 0.09;
    flLowerRx = 0.56;
    flFootRx = -0.24;

    frUpperRx = -0.28 - flinch * 0.1;
    frUpperRz = -0.09;
    frLowerRx = 0.52;
    frFootRx = -0.24;

    blUpperRx = 0.28;
    blLowerRx = -0.48;
    blFootRx = 0.2;
    brUpperRx = 0.28;
    brLowerRx = -0.48;
    brFootRx = 0.2;
  } else if (state === 'chase' || moveSpeed > 0.25) {
    // Locomotion quadrupède adaptative :
    // - À vitesse modérée : trot souple de traque.
    // - À pleine vitesse : vrai galop rotatoire lupin à 4 temps (lead/trail asymétrique avant & arrière,
    //   phase de suspension aérienne, flexion/extension complète de la colonne vertébrale et stabilisation du regard).
    const speedNorm = Math.max(0.35, Math.min(1.35, moveSpeed / 7.5));
    const cadence = 11.2 + speedNorm * 2.4;
    const cycle = isDiscontinuousJump
      ? time * 13.5 + seed
      : (dynamics.gaitPhase += dt * cadence);

    // Déphasage biomécanique du galop rotatoire (FL attaque, puis FR (lead), puis suspension, puis BR, puis BL)
    const flPhase = cycle;
    const frPhase = cycle + 0.58;
    const blPhase = cycle + Math.PI;
    const brPhase = cycle + Math.PI + 0.58;

    const spineFlex = Math.cos(cycle);
    const spineRate = Math.sin(cycle);

    // Suspension verticale et impulsion longitudinale du centre de masse deux fois par foulée
    rootDy = (Math.sin(cycle + 0.35) * 0.055 - 0.02) * H * speedNorm;
    rootDz = Math.cos(cycle) * 0.035 * H * speedNorm;
    rootDx = Math.sin(cycle * 0.5) * 0.015 * H;

    // Enroulement (gathering) et extension (stretching) de la colonne vertébrale
    pelvisRx = -spineFlex * 0.22 * speedNorm;
    pelvisRy = spineRate * 0.04;
    pelvisRz = Math.sin(cycle * 0.5) * 0.045;

    spineRx = spineFlex * 0.25 * speedNorm;
    spineRy = spineRate * 0.055;

    chestRx = spineFlex * 0.19 * speedNorm;
    chestRy = -spineRate * 0.055;
    chestRz = -Math.sin(cycle * 0.5) * 0.035;

    // Stabilisation vestibulo-oculaire : le cou et la tête compensent la bascule du thorax
    // pour garder les yeux verrouillés sur la proie
    neckRx = -spineFlex * 0.19 * speedNorm - 0.1;
    neckRy = spineRate * 0.035;
    headRx = -spineFlex * 0.15 * speedNorm - 0.05;
    headRy = -spineRate * 0.03;

    // Halètement dynamique pendant la course
    jawRx = 0.14 + Math.max(0, Math.sin(cycle)) * 0.12;

    // Oreilles profilées vers l'arrière avec rebond élastique à chaque foulée
    earLRx = -0.24 - spineFlex * 0.08;
    earLRz = -0.08;
    earRRx = -0.24 - spineFlex * 0.08;
    earRRz = 0.08;

    // Onde progressive retardée le long des 3 segments de la queue
    tail1Rx = 0.22 + Math.sin(cycle - 0.55) * 0.25 * speedNorm;
    tail1Ry = Math.cos(cycle * 0.5) * 0.14;
    tail2Rx = 0.14 + Math.sin(cycle - 1.15) * 0.32 * speedNorm;
    tail2Ry = Math.cos(cycle * 0.5 - 0.55) * 0.2;
    tail3Rx = 0.08 + Math.sin(cycle - 1.75) * 0.38 * speedNorm;
    tail3Ry = Math.cos(cycle * 0.5 - 1.1) * 0.26;

    // Cinématique à 3 articulations pour chaque patte avant (épaule -> coude/carpe -> patte digitigrade)
    const sFL = Math.sin(flPhase);
    const cFL = Math.cos(flPhase);
    const swingFL = Math.max(0, -cFL); // Phase de retour aérien
    const stanceFL = Math.max(0, cFL); // Phase d'appui et de poussée au sol
    flUpperRx = sFL * 0.72 * speedNorm;
    flLowerRx = (swingFL * 0.92 + stanceFL * 0.14) * speedNorm;
    flFootRx = (swingFL * 0.42 - sFL * 0.32) * speedNorm;

    const sFR = Math.sin(frPhase);
    const cFR = Math.cos(frPhase);
    const swingFR = Math.max(0, -cFR);
    const stanceFR = Math.max(0, cFR);
    frUpperRx = sFR * 0.72 * speedNorm;
    frLowerRx = (swingFR * 0.92 + stanceFR * 0.14) * speedNorm;
    frFootRx = (swingFR * 0.42 - sFR * 0.32) * speedNorm;

    // Cinématique à 3 articulations pour chaque patte arrière (hanche -> jarret -> patte digitigrade)
    const sBL = Math.sin(blPhase);
    const cBL = Math.cos(blPhase);
    const gatherBL = Math.max(0, cBL); // Regroupement sous le ventre
    const pushBL = Math.max(0, sBL); // Fin de poussée arrière
    blUpperRx = sBL * 0.75 * speedNorm;
    blLowerRx = (-gatherBL * 0.88 + pushBL * 0.22) * speedNorm;
    blFootRx = (gatherBL * 0.45 + pushBL * 0.35 - sBL * 0.2) * speedNorm;

    const sBR = Math.sin(brPhase);
    const cBR = Math.cos(brPhase);
    const gatherBR = Math.max(0, cBR);
    const pushBR = Math.max(0, sBR);
    brUpperRx = sBR * 0.75 * speedNorm;
    brLowerRx = (-gatherBR * 0.88 + pushBR * 0.22) * speedNorm;
    brFootRx = (gatherBR * 0.45 + pushBR * 0.35 - sBR * 0.2) * speedNorm;
  } else {
    // Repos vigilant de prédateur : respiration thoracique profonde, transfert de poids subtil,
    // flairage rapide du museau, pivotement radar indépendant des oreilles et onde souple de la queue en 3 segments
    const breath = Math.sin(time * 3.1 + seed);
    const weightShift = Math.sin(time * 1.35 + seed * 0.8);
    const sniffWindow = Math.max(0, Math.sin(time * 1.15 + seed));
    const sniff = Math.sin(time * 8.2 + seed * 1.3) * sniffWindow;
    const look = Math.sin(time * 1.6 + seed * 2.1);
    const earTwitchL = Math.pow(Math.max(0, Math.sin(time * 2.9 + seed * 1.7)), 6);
    const earTwitchR = Math.pow(Math.max(0, Math.sin(time * 3.4 + seed * 2.9 + 1.2)), 6);
    const tailWave = time * 2.7 + seed;

    rootDy = breath * 0.012 * H;
    rootDx = weightShift * 0.014 * H;

    pelvisRx = -breath * 0.025;
    pelvisRz = weightShift * 0.03;
    spineRx = breath * 0.04;
    spineRy = look * 0.035;
    chestRx = breath * 0.055;
    chestRy = look * 0.055;
    chestRz = -weightShift * 0.025;

    neckRx = -breath * 0.04 + sniff * 0.065;
    neckRy = look * 0.14;
    headRx = -0.04 + sniff * 0.095;
    headRy = look * 0.22;
    headRz = look * 0.07;

    // Légère respiration par la gueule
    jawRx = 0.04 + Math.max(0, breath) * 0.045 + Math.abs(sniff) * 0.04;

    // Oreilles dressées qui scrutent les sons environnants indépendamment
    earLRx = 0.06 + look * 0.08 - earTwitchL * 0.28;
    earLRz = -earTwitchL * 0.18;
    earRRx = 0.06 - look * 0.08 - earTwitchR * 0.28;
    earRRz = earTwitchR * 0.18;

    tail1Rx = -0.08 + breath * 0.04;
    tail1Ry = Math.sin(tailWave) * 0.17;
    tail2Rx = 0.06;
    tail2Ry = Math.sin(tailWave - 0.75) * 0.25;
    tail3Rx = 0.08;
    tail3Ry = Math.sin(tailWave - 1.45) * 0.32;

    // Micro-flexion des pattes accompagnant la respiration pour que les coussinets restent collés au sol
    const legBreath = breath * 0.025;
    flUpperRx = -legBreath + weightShift * 0.02;
    flLowerRx = legBreath * 1.8 - weightShift * 0.03;
    flFootRx = -legBreath * 0.8;

    frUpperRx = -legBreath - weightShift * 0.02;
    frLowerRx = legBreath * 1.8 + weightShift * 0.03;
    frFootRx = -legBreath * 0.8;

    blUpperRx = legBreath;
    blLowerRx = -legBreath * 1.8;
    blFootRx = legBreath * 0.8;

    brUpperRx = legBreath;
    brLowerRx = -legBreath * 1.8;
    brFootRx = legBreath * 0.8;
  }

  // Intégration des ressorts secondaires (mâchoire, oreilles, queue, recul thoracique)
  const jawDyn = stepWolfSpring1D(dynamics.jawSpring, jawRx, 260, 18, dt);
  const earLDyn = stepWolfSpring1D(dynamics.earSpringL, earLRx, 220, 15, dt);
  const earRDyn = stepWolfSpring1D(dynamics.earSpringR, earRRx, 220, 15, dt);
  const tailYawDyn = stepWolfSpring1D(dynamics.tailYawSpring, tail3Ry, 160, 12, dt);
  const tailPitchDyn = stepWolfSpring1D(dynamics.tailPitchSpring, tail2Rx, 170, 13, dt);
  const chestRecoilDyn = stepWolfSpring1D(dynamics.chestRecoilSpring, chestRx, 210, 16, dt);

  // Déplacement amorti du centre de masse (wolf_root)
  dynamics.rootOffset.x += (rootDx - dynamics.rootOffset.x) * blendAlpha;
  dynamics.rootOffset.y += (rootDy - dynamics.rootOffset.y) * blendAlpha;
  dynamics.rootOffset.z += (rootDz - dynamics.rootOffset.z) * blendAlpha;
  rig.root.position.set(
    baseRootPos.x + dynamics.rootOffset.x,
    baseRootPos.y + dynamics.rootOffset.y,
    baseRootPos.z + dynamics.rootOffset.z,
  );

  // Application amortie sur les 23 os articulés
  applyDampedWolfBone(rig.pelvis, rig, pelvisRx, pelvisRy, pelvisRz, blendAlpha);
  applyDampedWolfBone(rig.spine, rig, spineRx, spineRy, spineRz, blendAlpha);
  applyDampedWolfBone(
    rig.chest,
    rig,
    chestRx * 0.65 + chestRecoilDyn * 0.35,
    chestRy,
    chestRz,
    blendAlpha,
  );
  applyDampedWolfBone(rig.neck, rig, neckRx, neckRy, neckRz, blendAlpha);
  applyDampedWolfBone(rig.head, rig, headRx, headRy, headRz, blendAlpha);

  if (rig.jaw !== rig.head) {
    applyDampedWolfBone(
      rig.jaw,
      rig,
      jawRx * 0.6 + jawDyn * 0.4,
      jawRy,
      0,
      blendAlpha,
    );
  }
  if (rig.earL !== rig.head) {
    applyDampedWolfBone(
      rig.earL,
      rig,
      earLRx * 0.55 + earLDyn * 0.45,
      0,
      earLRz,
      blendAlpha,
    );
  }
  if (rig.earR !== rig.head) {
    applyDampedWolfBone(
      rig.earR,
      rig,
      earRRx * 0.55 + earRDyn * 0.45,
      0,
      earRRz,
      blendAlpha,
    );
  }

  applyDampedWolfBone(rig.tail1, rig, tail1Rx, tail1Ry, tail1Rz, blendAlpha);
  applyDampedWolfBone(
    rig.tail2,
    rig,
    tail2Rx * 0.65 + tailPitchDyn * 0.35,
    tail2Ry,
    tail2Rz,
    blendAlpha,
  );
  if (rig.tail3 !== rig.tail2 && rig.tail3 !== rig.pelvis) {
    applyDampedWolfBone(
      rig.tail3,
      rig,
      tail3Rx,
      tail3Ry * 0.6 + tailYawDyn * 0.4,
      tail3Rz,
      blendAlpha,
    );
  }

  applyDampedWolfBone(rig.legFLUpper, rig, flUpperRx, 0, flUpperRz, blendAlpha);
  applyDampedWolfBone(rig.legFLLower, rig, flLowerRx, 0, 0, blendAlpha);
  if (rig.footFL !== rig.legFLLower) {
    applyDampedWolfBone(rig.footFL, rig, flFootRx, 0, 0, blendAlpha);
  }

  applyDampedWolfBone(rig.legFRUpper, rig, frUpperRx, 0, frUpperRz, blendAlpha);
  applyDampedWolfBone(rig.legFRLower, rig, frLowerRx, 0, 0, blendAlpha);
  if (rig.footFR !== rig.legFRLower) {
    applyDampedWolfBone(rig.footFR, rig, frFootRx, 0, 0, blendAlpha);
  }

  applyDampedWolfBone(rig.legBLUpper, rig, blUpperRx, 0, blUpperRz, blendAlpha);
  applyDampedWolfBone(rig.legBLLower, rig, blLowerRx, 0, 0, blendAlpha);
  if (rig.footBL !== rig.legBLLower) {
    applyDampedWolfBone(rig.footBL, rig, blFootRx, 0, 0, blendAlpha);
  }

  applyDampedWolfBone(rig.legBRUpper, rig, brUpperRx, 0, brUpperRz, blendAlpha);
  applyDampedWolfBone(rig.legBRLower, rig, brLowerRx, 0, 0, blendAlpha);
  if (rig.footBR !== rig.legBRLower) {
    applyDampedWolfBone(rig.footBR, rig, brFootRx, 0, 0, blendAlpha);
  }
}

// ============================================================================
// 4. PNJ PRINCIPAL (MAI) — Squelette humanoïde 16 os & Animation hyper réaliste
// ============================================================================

function smootherstepC2(edge0: number, edge1: number, x: number): number {
  const t = Math.max(0, Math.min(1, (x - edge0) / Math.max(1e-6, edge1 - edge0)));
  return t * t * t * (t * (t * 6 - 15) + 10);
}

export interface MaiJiggleSpring3D {
  x: number;
  y: number;
  z: number;
  vx: number;
  vy: number;
  vz: number;
}

export interface MaiJigglePhysicsState {
  initialized: boolean;
  lastTime: number;
  lastRootY: number;
  lastRootVy: number;
  lastChestYaw: number;
  lastChestPitch: number;
  lastHeadYaw: number;
  lastPelvisRoll: number;
  readonly bustL: MaiJiggleSpring3D;
  readonly bustR: MaiJiggleSpring3D;
  readonly ponytail: MaiJiggleSpring3D;
  readonly sash: MaiJiggleSpring3D;
  readonly hip: MaiJiggleSpring3D;
}

export interface MaiSegmentedRig {
  readonly root: THREE.Bone;
  readonly pelvis: THREE.Bone;
  readonly waist: THREE.Bone;
  readonly chest: THREE.Bone;
  readonly neck: THREE.Bone;
  readonly head: THREE.Bone;
  readonly ponytail: THREE.Bone;
  readonly sashBack: THREE.Bone;
  readonly armLUpper: THREE.Bone;
  readonly armLLower: THREE.Bone;
  readonly armRUpper: THREE.Bone;
  readonly armRLower: THREE.Bone;
  readonly legLUpper: THREE.Bone;
  readonly legLLower: THREE.Bone;
  readonly footL: THREE.Bone;
  readonly legRUpper: THREE.Bone;
  readonly legRLower: THREE.Bone;
  readonly footR: THREE.Bone;
  readonly bustL: THREE.Bone;
  readonly bustR: THREE.Bone;
  readonly baseQuats: Map<THREE.Object3D, THREE.Quaternion>;
  readonly basePositions: Map<THREE.Object3D, THREE.Vector3>;
  readonly baseRootPos: THREE.Vector3;
  readonly rigHeight: number;
  readonly jiggle: MaiJigglePhysicsState;
}

/**
 * Classifie un point 3D normalisé `(vx, vy, vz)` (où `vy in [0..1]`) dans l'un des
 * 19 segments anatomiques indépendants de Mai (`1..19`, `0` étant `mai_root`).
 */
function classifyMaiAnatomicalSegment(vx: number, vy: number, vz: number): number {
  // 1. Queue de cheval arrière-droite (#6 — Jiggle Bone indépendant)
  if (vy >= 0.705 && vy <= 0.895 && vx < -0.038 && vz < -0.018) {
    return 6;
  }

  // 2. Bras gauche (#8 épaule/bras sup, #9 avant-bras/main — 100 % séparé de la hanche et de la cuisse)
  const hipToShoulderL = Math.max(0, Math.min(1, (vy - 0.5) / 0.14));
  const armLMinX = 0.108 - 0.026 * hipToShoulderL; // 0.108 au niveau de la main/hanche, 0.082 à l'épaule
  if (vy >= 0.432 && vy <= 0.705 && vx > armLMinX && vz > -0.058) {
    return vy >= 0.58 ? 8 : 9;
  }

  // 3. Bras droit & éventail (#10 épaule/bras sup, #11 avant-bras/main/éventail — 100 % séparé du buste et du cou)
  if (vy >= 0.495 && vy <= 0.762 && vx < -0.064 && vz > -0.012) {
    return vy < 0.605 ? 10 : 11;
  }

  // 4. Poitrine gauche (#18) et droite (#19) — Segments indépendants avec Jiggle Physics 3D
  if (vy >= 0.6 && vy <= 0.692 && vz > 0.044 && vx > -0.06 && vx < 0.066) {
    return vx >= -0.006 ? 18 : 19;
  }

  // 5. Ruban obi dorsal (#7 — Jiggle Bone indépendant, 100 % séparé de l'arrière des cuisses)
  if (vy >= 0.275 && vy <= 0.52 && vz < -0.038 && vx > -0.1 && vx < 0.072) {
    return 7;
  }

  // 6. Tête (#5) & Cou (#4)
  if (vy >= 0.808) return 5;
  if (vy >= 0.748) return 4;

  // 7. Cage thoracique (#3), Taille/Abdomen (#2), Bassin/Hanches (#1)
  if (vy >= 0.602) return 3;
  if (vy >= 0.518) return 2;
  if (vy >= 0.435) return 1;

  // 8. Jambes et pieds indépendants gauche (+X >= -0.025) et droite (-X < -0.025)
  const isLeftLeg = vx >= -0.025;
  if (vy >= 0.242) return isLeftLeg ? 12 : 15; // Cuisses (legLUpper / legRUpper)
  if (vy >= 0.092) return isLeftLeg ? 13 : 16; // Tibias/mollets (legLLower / legRLower)
  return isLeftLeg ? 14 : 17; // Chevilles & pieds articulés (footL / footR)
}

/**
 * Découpe topologiquement le maillage de Mai en 19 parties anatomiques 100 % indépendantes :
 * - Duplique les sommets à chaque frontière entre deux segments pour qu'AUCUN triangle ne soit
 *   jamais partagé entre deux os différents (`skinWeight = 1.0` pur par segment -> 0.000 % d'étirement de texture).
 * - Détecte toutes les arêtes de coupe `(segmentA <-> segmentB)` et referme chaque ouverture par
 *   une rotule sphérique interne (`ball-and-socket joint cap`) portant les UV de la bordure,
 *   empêchant tout trou ou vide interne lors des rotations amples et du jiggle physics.
 */
function buildSegmentedMaiGeometry(
  srcGeom: THREE.BufferGeometry,
  H: number,
): THREE.BufferGeometry {
  const posAttr = srcGeom.getAttribute('position');
  const normAttr = srcGeom.getAttribute('normal');
  const uvAttr = srcGeom.getAttribute('uv');
  const indexAttr = srcGeom.getIndex();

  const srcVCount = posAttr.count;
  const idxArray = indexAttr
    ? indexAttr.array
    : Uint32Array.from({ length: srcVCount }, (_, i) => i);
  const triCount = Math.floor(idxArray.length / 3);

  // 1. Classification de chaque triangle par son centroïde 3D
  const triSeg = new Uint8Array(triCount);
  const segCentroidX = new Float64Array(20);
  const segCentroidY = new Float64Array(20);
  const segCentroidZ = new Float64Array(20);
  const segTriCounts = new Int32Array(20);

  for (let t = 0; t < triCount; t++) {
    const a = idxArray[t * 3];
    const b = idxArray[t * 3 + 1];
    const c = idxArray[t * 3 + 2];

    const cx = (posAttr.getX(a) + posAttr.getX(b) + posAttr.getX(c)) / (3 * H);
    const cy = (posAttr.getY(a) + posAttr.getY(b) + posAttr.getY(c)) / (3 * H);
    const cz = (posAttr.getZ(a) + posAttr.getZ(b) + posAttr.getZ(c)) / (3 * H);

    const s = classifyMaiAnatomicalSegment(cx, cy, cz);
    triSeg[t] = s;
    segCentroidX[s] += cx * H;
    segCentroidY[s] += cy * H;
    segCentroidZ[s] += cz * H;
    segTriCounts[s] += 1;
  }

  for (let s = 1; s < 20; s++) {
    if (segTriCounts[s] > 0) {
      const inv = 1 / segTriCounts[s];
      segCentroidX[s] *= inv;
      segCentroidY[s] *= inv;
      segCentroidZ[s] *= inv;
    }
  }

  // 2. Soudure spatiale virtuelle sans allocation de chaînes (clé entière 45 bits)
  const weldMap = new Map<number, number>();
  const vCluster = new Int32Array(srcVCount);
  let clusterCount = 0;
  const invH2500 = 2500 / H;
  for (let i = 0; i < srcVCount; i++) {
    const qx = (Math.round(posAttr.getX(i) * invH2500) + 16384) & 0x7fff;
    const qy = (Math.round(posAttr.getY(i) * invH2500) + 16384) & 0x7fff;
    const qz = (Math.round(posAttr.getZ(i) * invH2500) + 16384) & 0x7fff;
    const key = qx * 1073741824 + (qy << 15) + qz;
    let cid = weldMap.get(key);
    if (cid === undefined) {
      cid = clusterCount++;
      weldMap.set(key, cid);
    }
    vCluster[i] = cid;
  }

  const totalHalfEdges = triCount * 3;
  const heU = new Int32Array(totalHalfEdges);
  const heV = new Int32Array(totalHalfEdges);
  const nextHalfEdge = new Int32Array(totalHalfEdges).fill(-1);
  const headEdgeMap = new Map<number, number>();

  for (let t = 0; t < triCount; t++) {
    const base = t * 3;
    const i0 = idxArray[base];
    const i1 = idxArray[base + 1];
    const i2 = idxArray[base + 2];

    for (let e = 0; e < 3; e++) {
      const u = e === 0 ? i0 : e === 1 ? i1 : i2;
      const v = e === 0 ? i1 : e === 1 ? i2 : i0;
      const cu = vCluster[u];
      const cv = vCluster[v];
      if (cu === cv) continue;
      const heIdx = base + e;
      heU[heIdx] = u;
      heV[heIdx] = v;
      const eKey = cu < cv ? cu * 65536 + cv : cv * 65536 + cu;
      const prevHead = headEdgeMap.get(eKey);
      if (prevHead !== undefined) {
        nextHalfEdge[heIdx] = prevHead;
      }
      headEdgeMap.set(eKey, heIdx);
    }
  }

  // Collecte les arêtes de coupe orientées par interface (seg -> neighborSeg)
  const cutInterfaces = new Map<number, Array<{ u: number; v: number }>>();
  for (const headHe of headEdgeMap.values()) {
    const secondHe = nextHalfEdge[headHe];
    if (secondHe === -1) continue;
    const firstSeg = triSeg[(headHe / 3) | 0];
    let hasDiff = false;
    for (let cur = secondHe; cur !== -1; cur = nextHalfEdge[cur]) {
      if (triSeg[(cur / 3) | 0] !== firstSeg) {
        hasDiff = true;
        break;
      }
    }
    if (!hasDiff) continue;

    for (let curA = headHe; curA !== -1; curA = nextHalfEdge[curA]) {
      const segA = triSeg[(curA / 3) | 0];
      let neighborSeg = 0;
      for (let curB = headHe; curB !== -1; curB = nextHalfEdge[curB]) {
        const segB = triSeg[(curB / 3) | 0];
        if (segB !== segA) {
          neighborSeg = segB;
          break;
        }
      }
      if (neighborSeg === 0) continue;
      const interfaceKey = segA * 32 + neighborSeg;
      let edges = cutInterfaces.get(interfaceKey);
      if (!edges) {
        edges = [];
        cutInterfaces.set(interfaceKey, edges);
      }
      edges.push({ u: heU[curA], v: heV[curA] });
    }
  }

  // 3. Construction des tableaux de sommets 100 % découplés par segment + rotules de fermeture
  const outPos: number[] = [];
  const outNorm: number[] = [];
  const outUv: number[] = [];
  const outSkinIdx: number[] = [];
  const outSkinW: number[] = [];
  const outIndices: number[] = [];

  const splitVertexLookup = new Int32Array(srcVCount * 32).fill(-1);

  const getOrCreateSegmentVertex = (origIdx: number, seg: number): number => {
    const key = origIdx * 32 + seg;
    const existing = splitVertexLookup[key];
    if (existing !== -1) return existing;

    const newIdx = outPos.length / 3;
    splitVertexLookup[key] = newIdx;

    outPos.push(posAttr.getX(origIdx), posAttr.getY(origIdx), posAttr.getZ(origIdx));
    if (normAttr) {
      outNorm.push(normAttr.getX(origIdx), normAttr.getY(origIdx), normAttr.getZ(origIdx));
    } else {
      outNorm.push(0, 1, 0);
    }
    if (uvAttr) {
      outUv.push(uvAttr.getX(origIdx), uvAttr.getY(origIdx));
    } else {
      outUv.push(0.5, 0.5);
    }

    // Poids rigide 100 % sur l'os du segment -> zéro étirement de texture !
    outSkinIdx.push(seg, 0, 0, 0);
    outSkinW.push(1, 0, 0, 0);
    return newIdx;
  };

  for (let t = 0; t < triCount; t++) {
    const s = triSeg[t];
    const a = getOrCreateSegmentVertex(idxArray[t * 3], s);
    const b = getOrCreateSegmentVertex(idxArray[t * 3 + 1], s);
    const c = getOrCreateSegmentVertex(idxArray[t * 3 + 2], s);
    outIndices.push(a, b, c);
  }

  // 4. Génération des capsules de rotules sphériques (ball-and-socket joint caps) sur chaque coupe
  for (const [interfaceKey, edges] of cutInterfaces.entries()) {
    if (edges.length < 2) continue;
    const seg = Math.floor(interfaceKey / 32);

    let sumX = 0,
      sumY = 0,
      sumZ = 0;
    let sumU = 0,
      sumV = 0;
    const count = edges.length * 2;

    for (let i = 0; i < edges.length; i++) {
      const { u, v } = edges[i];
      sumX += posAttr.getX(u) + posAttr.getX(v);
      sumY += posAttr.getY(u) + posAttr.getY(v);
      sumZ += posAttr.getZ(u) + posAttr.getZ(v);
      if (uvAttr) {
        sumU += uvAttr.getX(u) + uvAttr.getX(v);
        sumV += uvAttr.getY(u) + uvAttr.getY(v);
      }
    }

    const meanX = sumX / count;
    const meanY = sumY / count;
    const meanZ = sumZ / count;
    const meanU = uvAttr ? sumU / count : 0.5;
    const meanV = uvAttr ? sumV / count : 0.5;

    // Direction sortante de la coupe (du centroïde du segment vers le centre de la section coupée)
    let dirX = meanX - segCentroidX[seg];
    let dirY = meanY - segCentroidY[seg];
    let dirZ = meanZ - segCentroidZ[seg];
    const dirLen = Math.hypot(dirX, dirY, dirZ);
    if (dirLen > 1e-5) {
      dirX /= dirLen;
      dirY /= dirLen;
      dirZ /= dirLen;
    } else {
      dirY = 1;
    }

    // Dôme de rotule légèrement bombé (0.6 % de H) pour emboîter parfaitement l'articulation
    const domeInset = 0.006 * H;
    const capIdx = outPos.length / 3;
    outPos.push(meanX + dirX * domeInset, meanY + dirY * domeInset, meanZ + dirZ * domeInset);
    outNorm.push(dirX, dirY, dirZ);
    outUv.push(meanU, meanV);
    outSkinIdx.push(seg, 0, 0, 0);
    outSkinW.push(1, 0, 0, 0);

    for (let i = 0; i < edges.length; i++) {
      const uSplit = getOrCreateSegmentVertex(edges[i].u, seg);
      const vSplit = getOrCreateSegmentVertex(edges[i].v, seg);
      // Orientation inversée (vSplit, uSplit, capIdx) pour fermer le volume du segment vers l'extérieur
      outIndices.push(vSplit, uSplit, capIdx);
    }
  }

  const segmentedGeom = new THREE.BufferGeometry();
  segmentedGeom.setAttribute('position', new THREE.Float32BufferAttribute(outPos, 3));
  segmentedGeom.setAttribute('normal', new THREE.Float32BufferAttribute(outNorm, 3));
  segmentedGeom.setAttribute('uv', new THREE.Float32BufferAttribute(outUv, 2));
  segmentedGeom.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(outSkinIdx, 4));
  segmentedGeom.setAttribute('skinWeight', new THREE.Float32BufferAttribute(outSkinW, 4));

  if (outPos.length / 3 > 65535) {
    segmentedGeom.setIndex(new THREE.Uint32BufferAttribute(outIndices, 1));
  } else {
    segmentedGeom.setIndex(new THREE.Uint16BufferAttribute(outIndices, 1));
  }
  segmentedGeom.computeBoundingBox();
  segmentedGeom.computeBoundingSphere();
  return segmentedGeom;
}

/**
 * Convertit le maillage de Mai (`npc_start_mai.glb`) en un `THREE.SkinnedMesh` segmenté en
 * 20 os indépendants (racine CoM + 19 segments anatomiques et os de Jiggle Physics 3D) :
 * - Chaque partie du corps (bassin, taille, thorax, poitrine gauche `bustL`, poitrine droite `bustR`,
 *   cou, tête, queue de cheval `ponytail`, ruban dorsal `sashBack`, bras/avant-bras gauche et droit,
 *   cuisses, tibias et pieds gauche/droit `footL`/`footR`) possède ses propres sommets découplés
 *   et ses rotules d'articulation fermées -> 0.000 % d'étirement de texture.
 */
export function attachProceduralMaiRig(sceneRoot: THREE.Group): void {
  let targetMesh: THREE.Mesh | null = null;
  sceneRoot.traverse((obj) => {
    const m = obj as THREE.Mesh;
    if (m.isMesh && !(m as THREE.SkinnedMesh).isSkinnedMesh && m.geometry) {
      targetMesh = m;
    }
  });
  if (!targetMesh) return;

  const mesh = targetMesh as THREE.Mesh;
  sceneRoot.updateMatrixWorld(true);

  const rawGeom = mesh.geometry.clone();
  rawGeom.applyMatrix4(mesh.matrixWorld);
  rawGeom.computeBoundingBox();
  const box = rawGeom.boundingBox;
  if (!box || box.isEmpty()) return;

  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  if (size.y < 1e-4) return;

  // Recentre les semelles à Y = 0 et l'axe médian sur (0, 0)
  rawGeom.translate(-center.x, -box.min.y, -center.z);
  rawGeom.computeBoundingBox();

  const H = size.y;

  // Hiérarchie des 20 os anatomiques & Jiggle Physics (0..19)
  const bRoot = new THREE.Bone();
  bRoot.name = 'mai_root';
  bRoot.position.set(0, 0.48 * H, 0);

  const bPelvis = new THREE.Bone();
  bPelvis.name = 'mai_pelvis';
  bPelvis.position.set(0, 0, 0);
  bRoot.add(bPelvis);

  const bSashBack = new THREE.Bone();
  bSashBack.name = 'mai_sash_back';
  bSashBack.position.set(0, 0.01 * H, -0.052 * H);
  bPelvis.add(bSashBack);

  const bWaist = new THREE.Bone();
  bWaist.name = 'mai_waist';
  bWaist.position.set(0, 0.045 * H, 0);
  bPelvis.add(bWaist);

  const bChest = new THREE.Bone();
  bChest.name = 'mai_chest';
  bChest.position.set(0, 0.085 * H, 0.006 * H);
  bWaist.add(bChest);

  // Os de Jiggle Physics de la poitrine gauche (+X, #18) et droite (-X, #19) attachés au thorax
  const bBustL = new THREE.Bone();
  bBustL.name = 'mai_bust_l';
  bBustL.position.set(0.028 * H, 0.038 * H, 0.048 * H);
  bChest.add(bBustL);

  const bBustR = new THREE.Bone();
  bBustR.name = 'mai_bust_r';
  bBustR.position.set(-0.034 * H, 0.038 * H, 0.048 * H);
  bChest.add(bBustR);

  const bNeck = new THREE.Bone();
  bNeck.name = 'mai_neck';
  bNeck.position.set(-0.008 * H, 0.14 * H, 0.008 * H);
  bChest.add(bNeck);

  const bHead = new THREE.Bone();
  bHead.name = 'mai_head';
  bHead.position.set(-0.006 * H, 0.06 * H, 0.01 * H);
  bNeck.add(bHead);

  const bPonytail = new THREE.Bone();
  bPonytail.name = 'mai_ponytail';
  bPonytail.position.set(-0.055 * H, 0.015 * H, -0.05 * H);
  bHead.add(bPonytail);

  // Bras gauche (+X) : épaule (#8) -> coude/avant-bras/main (#9)
  const bArmLU = new THREE.Bone();
  bArmLU.name = 'mai_arm_l_upper';
  bArmLU.position.set(0.085 * H, 0.075 * H, 0);
  bChest.add(bArmLU);

  const bArmLL = new THREE.Bone();
  bArmLL.name = 'mai_arm_l_lower';
  bArmLL.position.set(0.038 * H, -0.105 * H, 0.008 * H);
  bArmLU.add(bArmLL);

  // Bras droit (-X) : épaule (#10) -> coude/avant-bras/éventail (#11)
  const bArmRU = new THREE.Bone();
  bArmRU.name = 'mai_arm_r_upper';
  bArmRU.position.set(-0.08 * H, 0.065 * H, 0.012 * H);
  bChest.add(bArmRU);

  const bArmRL = new THREE.Bone();
  bArmRL.name = 'mai_arm_r_lower';
  bArmRL.position.set(-0.02 * H, -0.065 * H, 0.038 * H);
  bArmRU.add(bArmRL);

  // Jambe gauche (+X) : hanche (#12, Y=0.435H) -> genou (#13, Y=0.242H) -> cheville/pied (#14, Y=0.092H)
  const bLegLU = new THREE.Bone();
  bLegLU.name = 'mai_leg_l_upper';
  bLegLU.position.set(0.052 * H, -0.045 * H, 0.008 * H);
  bPelvis.add(bLegLU);

  const bLegLL = new THREE.Bone();
  bLegLL.name = 'mai_leg_l_lower';
  bLegLL.position.set(0.01 * H, -0.193 * H, 0);
  bLegLU.add(bLegLL);

  const bFootL = new THREE.Bone();
  bFootL.name = 'mai_foot_l';
  bFootL.position.set(0.005 * H, -0.15 * H, 0.01 * H);
  bLegLL.add(bFootL);

  // Jambe droite (-X) : hanche (#15, Y=0.435H) -> genou (#16, Y=0.242H) -> cheville/pied (#17, Y=0.092H)
  const bLegRU = new THREE.Bone();
  bLegRU.name = 'mai_leg_r_upper';
  bLegRU.position.set(-0.078 * H, -0.045 * H, 0.008 * H);
  bPelvis.add(bLegRU);

  const bLegRL = new THREE.Bone();
  bLegRL.name = 'mai_leg_r_lower';
  bLegRL.position.set(-0.028 * H, -0.193 * H, 0);
  bLegRU.add(bLegRL);

  const bFootR = new THREE.Bone();
  bFootR.name = 'mai_foot_r';
  bFootR.position.set(-0.015 * H, -0.15 * H, 0.01 * H);
  bLegRL.add(bFootR);

  const bones: THREE.Bone[] = [
    bRoot, // 0
    bPelvis, // 1
    bWaist, // 2
    bChest, // 3
    bNeck, // 4
    bHead, // 5
    bPonytail, // 6
    bSashBack, // 7
    bArmLU, // 8
    bArmLL, // 9
    bArmRU, // 10
    bArmRL, // 11
    bLegLU, // 12
    bLegLL, // 13
    bFootL, // 14
    bLegRU, // 15
    bLegRL, // 16
    bFootR, // 17
    bBustL, // 18
    bBustR, // 19
  ];

  const segmentedGeom = buildSegmentedMaiGeometry(rawGeom, H);
  rawGeom.dispose();

  const skinnedMesh = new THREE.SkinnedMesh(segmentedGeom, mesh.material);
  skinnedMesh.name = 'Mai_SkinnedMesh';
  skinnedMesh.castShadow = mesh.castShadow;
  skinnedMesh.receiveShadow = mesh.receiveShadow;
  skinnedMesh.frustumCulled = false;

  skinnedMesh.add(bRoot);
  const skeleton = new THREE.Skeleton(bones);
  skinnedMesh.bind(skeleton);

  sceneRoot.clear();
  sceneRoot.position.set(0, 0, 0);
  sceneRoot.rotation.set(0, 0, 0);
  sceneRoot.scale.set(1, 1, 1);
  sceneRoot.add(skinnedMesh);
  sceneRoot.updateMatrixWorld(true);
}

function createZeroSpring3D(): MaiJiggleSpring3D {
  return { x: 0, y: 0, z: 0, vx: 0, vy: 0, vz: 0 };
}

export function extractMaiSegmentedRig(modelRoot: THREE.Object3D): MaiSegmentedRig | null {
  const baseQuats = new Map<THREE.Object3D, THREE.Quaternion>();
  const basePositions = new Map<THREE.Object3D, THREE.Vector3>();
  const grab = (name: string): THREE.Bone | null => {
    const b = (modelRoot.getObjectByName(name) as THREE.Bone | undefined) ?? null;
    if (b) {
      baseQuats.set(b, b.quaternion.clone());
      basePositions.set(b, b.position.clone());
    }
    return b;
  };
  const root = grab('mai_root');
  const pelvis = grab('mai_pelvis');
  const waist = grab('mai_waist');
  const chest = grab('mai_chest');
  const neck = grab('mai_neck');
  const head = grab('mai_head');
  const ponytail = grab('mai_ponytail');
  const sashBack = grab('mai_sash_back');
  const armLUpper = grab('mai_arm_l_upper');
  const armLLower = grab('mai_arm_l_lower');
  const armRUpper = grab('mai_arm_r_upper');
  const armRLower = grab('mai_arm_r_lower');
  const legLUpper = grab('mai_leg_l_upper');
  const legLLower = grab('mai_leg_l_lower');
  const footL = grab('mai_foot_l');
  const legRUpper = grab('mai_leg_r_upper');
  const legRLower = grab('mai_leg_r_lower');
  const footR = grab('mai_foot_r');
  const bustL = grab('mai_bust_l');
  const bustR = grab('mai_bust_r');

  if (!root || !pelvis || !waist || !chest || !head) return null;
  const baseRootPos = root.position.clone();
  const rigHeight = Math.max(1e-3, baseRootPos.y / 0.48);

  return {
    root,
    pelvis,
    waist,
    chest,
    neck: neck ?? chest,
    head,
    ponytail: ponytail ?? head,
    sashBack: sashBack ?? pelvis,
    armLUpper: armLUpper ?? chest,
    armLLower: armLLower ?? chest,
    armRUpper: armRUpper ?? chest,
    armRLower: armRLower ?? chest,
    legLUpper: legLUpper ?? pelvis,
    legLLower: legLLower ?? pelvis,
    footL: footL ?? legLLower ?? pelvis,
    legRUpper: legRUpper ?? pelvis,
    legRLower: legRLower ?? pelvis,
    footR: footR ?? legRLower ?? pelvis,
    bustL: bustL ?? chest,
    bustR: bustR ?? chest,
    baseQuats,
    basePositions,
    baseRootPos,
    rigHeight,
    jiggle: {
      initialized: false,
      lastTime: 0,
      lastRootY: 0,
      lastRootVy: 0,
      lastChestYaw: 0,
      lastChestPitch: 0,
      lastHeadYaw: 0,
      lastPelvisRoll: 0,
      bustL: createZeroSpring3D(),
      bustR: createZeroSpring3D(),
      ponytail: createZeroSpring3D(),
      sash: createZeroSpring3D(),
      hip: createZeroSpring3D(),
    },
  };
}

/**
 * Intègre un oscillateur harmonique amorti 3D (loi de Hooke + amortissement visqueux)
 * `a = -stiffness * (pos - target) - damping * vel + impulseForce` avec sous-pas stables.
 */
function stepJiggleSpring3D(
  spring: MaiJiggleSpring3D,
  targetX: number,
  targetY: number,
  targetZ: number,
  forceX: number,
  forceY: number,
  forceZ: number,
  stiffness: number,
  damping: number,
  dt: number,
  maxAmplitude: number,
): void {
  const steps = Math.max(1, Math.min(8, Math.ceil(dt / 0.006)));
  const h = dt / steps;
  for (let s = 0; s < steps; s++) {
    const ax = -stiffness * (spring.x - targetX) - damping * spring.vx + forceX;
    const ay = -stiffness * (spring.y - targetY) - damping * spring.vy + forceY;
    const az = -stiffness * (spring.z - targetZ) - damping * spring.vz + forceZ;

    spring.vx += ax * h;
    spring.vy += ay * h;
    spring.vz += az * h;

    spring.x = THREE.MathUtils.clamp(spring.x + spring.vx * h, -maxAmplitude, maxAmplitude);
    spring.y = THREE.MathUtils.clamp(spring.y + spring.vy * h, -maxAmplitude, maxAmplitude);
    spring.z = THREE.MathUtils.clamp(spring.z + spring.vz * h, -maxAmplitude, maxAmplitude);
  }
}

/** Période complète (en secondes) entre deux sauts réalistes de Mai. */
export const MAI_JUMP_CYCLE_PERIOD = 5.6;
/** Début de la fenêtre de saut (en secondes) dans la période `MAI_JUMP_CYCLE_PERIOD`. */
export const MAI_JUMP_WINDOW_START = 1.8;
/** Durée totale de la séquence biomécanique du saut (élan -> poussée -> vol parabolique -> réception -> rebond jiggle). */
export const MAI_JUMP_DURATION = 1.48;

/**
 * Animation biomécanique intégrale sur 20 os indépendants + moteur de Jiggle Physics 3D :
 * - Zéro étirement de texture : chacune des 19 parties du corps est segmentée avec ses propres sommets
 *   et articulée autour de rotules fermées.
 * - Toutes les parties du corps sont animées simultanément : bassin, taille, thorax, poitrine gauche & droite,
 *   cou, tête, queue de cheval, ruban dorsal, épaules, avant-bras/éventail, cuisses, tibias ET chevilles/pieds (`footL`/`footR`).
 * - Saut réaliste périodique avec :
 *   1. Dorsiflexion des chevilles gardant les pieds bien à plat au sol pendant l'accroupissement d'appel,
 *   2. Extension explosive des hanches/genoux + plantarflexion des chevilles (pointes de pieds tendues au décollage),
 *   3. Vol balistique parabolique avec regroupement asymétrique naturel des jambes et flottement en apesanteur,
 *   4. Réception amortie pointe-talon + compression des genoux/hanches,
 *   5. Jiggle Physics ressort-amortisseur 3D (Hooke + Damping) faisant rebondir dynamiquement la poitrine (`bustL`, `bustR`),
 *      la queue de cheval (`ponytail`), le ruban dorsal (`sashBack`) et le bassin (`hip`) selon l'accélération et l'impact.
 */
export function updateMaiRealisticRig(
  rig: MaiSegmentedRig,
  state: 'idle' | 'greet' | 'talk',
  time: number,
  phase: number,
  localPlayerAngleYaw: number,
): void {
  const { baseQuats, basePositions, baseRootPos, rigHeight, jiggle } = rig;
  const clampedLookYaw = Math.tanh(localPlayerAngleYaw * 1.15) * 0.44;

  // Respiration organique multi-harmonique
  const rawBreath = Math.sin(time * 2.25 + phase);
  const breath = rawBreath + 0.18 * Math.sin(time * 4.5 + phase);
  const breathVel = Math.cos(time * 2.25 + phase) * 2.25;

  // Contrapposto vivant et transfert d'appui continu entre les deux jambes
  const weightShift = Math.sin(time * 1.15 + phase * 0.7);
  const weightShiftVel = Math.cos(time * 1.15 + phase * 0.7) * 1.15;
  const weightShiftFast = Math.sin(time * 2.3 + phase * 1.1);
  const microSway = Math.cos(time * 1.65 + phase * 1.3);

  // Brise naturelle
  const breeze1 = Math.sin(time * 2.85 + phase);
  const breeze2 = Math.cos(time * 2.2 + phase * 1.4);

  // ==========================================================================
  // A. POSTURE DYNAMIQUE DE BASE (Idle / Greet / Talk)
  // ==========================================================================
  let pelvisRx = 0,
    pelvisRy = 0,
    pelvisRz = 0;
  let waistRx = 0,
    waistRy = 0,
    waistRz = 0;
  let chestRx = 0,
    chestRy = 0,
    chestRz = 0;
  let neckRx = 0,
    neckRy = 0,
    neckRz = 0;
  let headRx = 0,
    headRy = 0,
    headRz = 0;

  let armRUpperRx = 0,
    armRUpperRy = 0,
    armRUpperRz = 0;
  let armRLowerRx = 0,
    armRLowerRy = 0,
    armRLowerRz = 0;
  let armLUpperRx = 0,
    armLUpperRy = 0,
    armLUpperRz = 0;
  let armLLowerRx = 0,
    armLLowerRy = 0,
    armLLowerRz = 0;

  if (state === 'talk') {
    const syllable = Math.sin(time * 7.8 + phase);
    const emphasis = Math.sin(time * 3.1 + phase);
    const gesture = Math.cos(time * 3.8 + phase);

    pelvisRx = 0.012 + breath * 0.006;
    pelvisRy = emphasis * 0.032;
    pelvisRz = weightShift * 0.034;

    waistRx = 0.02 + breath * 0.016;
    waistRy = -emphasis * 0.035;
    waistRz = -weightShift * 0.036;

    chestRx = 0.026 + breath * 0.024 + emphasis * 0.02;
    chestRy = clampedLookYaw * 0.16 + gesture * 0.045;
    chestRz = -weightShift * 0.02;

    neckRx = 0.018 + syllable * 0.024;
    neckRy = clampedLookYaw * 0.36 + emphasis * 0.03;
    neckRz = gesture * 0.022;

    headRx = 0.024 + syllable * 0.038;
    headRy = clampedLookYaw * 0.48 - emphasis * 0.022;
    headRz = emphasis * 0.034;

    armRUpperRx = 0.055 + gesture * 0.065;
    armRUpperRy = emphasis * 0.055;
    armRUpperRz = -0.03 + syllable * 0.03;

    armRLowerRx = 0.075 + syllable * 0.075;
    armRLowerRy = gesture * 0.06;
    armRLowerRz = 0.04 + emphasis * 0.025;

    armLUpperRx = 0.025 - gesture * 0.04;
    armLUpperRy = -0.025 + emphasis * 0.02;
    armLUpperRz = 0.025 + breath * 0.02;

    armLLowerRx = 0.048 + emphasis * 0.045;
    armLLowerRy = gesture * 0.025;
    armLLowerRz = -0.018 + syllable * 0.015;
  } else if (state === 'greet') {
    const bowWave = Math.sin(time * 2.4 + phase) * 0.5 + 0.5;
    const fanFlutter = Math.sin(time * 5.2 + phase);

    pelvisRx = 0.025 * bowWave;
    pelvisRy = weightShift * 0.028;
    pelvisRz = weightShift * 0.032;

    waistRx = 0.048 + bowWave * 0.045;
    waistRy = -weightShift * 0.028;
    waistRz = -weightShift * 0.032;

    chestRx = 0.058 + bowWave * 0.048 + breath * 0.02;
    chestRy = clampedLookYaw * 0.16 + microSway * 0.02;
    chestRz = -weightShift * 0.016;

    neckRx = -0.026 + bowWave * 0.022;
    neckRy = clampedLookYaw * 0.36;
    neckRz = 0.016 * microSway;

    headRx = -0.032 + breath * 0.018;
    headRy = clampedLookYaw * 0.48;
    headRz = 0.025 * Math.sin(time * 2.0 + phase);

    armRUpperRx = 0.068 + bowWave * 0.06;
    armRUpperRy = 0.04 + fanFlutter * 0.02;
    armRUpperRz = -0.038 + fanFlutter * 0.028;

    armRLowerRx = 0.088 + fanFlutter * 0.055;
    armRLowerRy = 0.035 + bowWave * 0.025;
    armRLowerRz = 0.028 + fanFlutter * 0.02;

    armLUpperRx = 0.03 + bowWave * 0.02;
    armLUpperRy = -0.024 + microSway * 0.015;
    armLUpperRz = 0.028 + breath * 0.018;

    armLLowerRx = 0.048 + bowWave * 0.025;
    armLLowerRy = 0.015 * fanFlutter;
    armLLowerRz = -0.012 + breath * 0.012;
  } else {
    const lookDrift = Math.sin(time * 0.85 + phase * 1.7) * 0.105;
    const lookPitch = Math.sin(time * 1.25 + phase * 1.1) * 0.028;

    pelvisRx = 0.01 + breath * 0.006;
    pelvisRy = weightShift * 0.034;
    pelvisRz = weightShift * 0.038;

    waistRx = 0.014 + breath * 0.016;
    waistRy = -weightShift * 0.032;
    waistRz = -weightShift * 0.04;

    chestRx = 0.018 + breath * 0.024;
    chestRy = microSway * 0.025 + clampedLookYaw * 0.15;
    chestRz = -weightShift * 0.022;

    neckRx = -0.01 + lookPitch * 0.45;
    neckRy = lookDrift * 0.42 + clampedLookYaw * 0.35;
    neckRz = weightShift * 0.018;

    headRx = -0.014 + lookPitch + breath * 0.015;
    headRy = lookDrift * 0.65 + clampedLookYaw * 0.48;
    headRz = microSway * 0.024;

    armRUpperRx = 0.028 + breath * 0.025;
    armRUpperRy = microSway * 0.026;
    armRUpperRz = -0.024 - breath * 0.018;

    armRLowerRx = 0.045 + Math.sin(time * 2.3 + phase) * 0.032;
    armRLowerRy = microSway * 0.022;
    armRLowerRz = 0.02 + breath * 0.015;

    armLUpperRx = 0.02 - breath * 0.018;
    armLUpperRy = -microSway * 0.022;
    armLUpperRz = 0.024 + breath * 0.018;

    armLLowerRx = 0.036 + Math.cos(time * 2.0 + phase) * 0.026;
    armLLowerRy = weightShift * 0.018;
    armLLowerRz = -0.014 + breath * 0.012;
  }

  // Jambes en contrapposto dynamique continu + micro-flexion respiratoire
  const breathKnee = Math.max(0, -rawBreath) * 0.026;
  const bendL = Math.max(0, weightShift) * 0.105 + breathKnee + 0.018;
  const bendR = Math.max(0, -weightShift) * 0.105 + breathKnee + 0.018;

  let legLUpperRx = -bendL * 0.52;
  let legLUpperRy = weightShift * 0.022;
  let legLUpperRz = -weightShift * 0.026;
  let legLLowerRx = bendL * 0.98;
  let legLLowerRy = -weightShiftFast * 0.012;
  let legLLowerRz = weightShift * 0.012;

  let legRUpperRx = -bendR * 0.52;
  let legRUpperRy = weightShift * 0.022;
  let legRUpperRz = -weightShift * 0.026;
  let legRLowerRx = bendR * 0.98;
  let legRLowerRy = weightShiftFast * 0.012;
  let legRLowerRz = weightShift * 0.012;

  // ==========================================================================
  // B. SAUT BIOMÉCANIQUE PÉRIODIQUE EN 5 PHASES & ONDES DE CHOC INERTIELLES
  // ==========================================================================
  const cycleT =
    (((time + phase * 0.85) % MAI_JUMP_CYCLE_PERIOD) + MAI_JUMP_CYCLE_PERIOD) %
    MAI_JUMP_CYCLE_PERIOD;
  const jumpElapsed = cycleT - MAI_JUMP_WINDOW_START;

  let jumpLiftY = 0; // Élévation aérienne parabolique du centre de masse (en unités de H)
  let jumpArcZ = 0; // Léger transfert sagittal avant/arrière pendant l'appel et le saut
  let airborneMask = 0; // 0 au sol, 1 en plein vol
  let anklePlantarExtension = 0; // Extension des chevilles (pointes de pieds) au décollage et en vol
  let chestJumpScale = 0;

  // Réponse impulsionnelle analytique sous-amortie (pour cohérence déterministe & excitation du jiggle)
  let analyticalBustBounceY = 0;
  let analyticalBustPitch = 0;
  let analyticalHairWhip = 0;
  let analyticalSashWhip = 0;
  let analyticalHipBounce = 0;

  if (jumpElapsed >= 0 && jumpElapsed <= MAI_JUMP_DURATION) {
    const tCrouchEnd = 0.28;
    const tPushEnd = 0.38;
    const tAirEnd = 0.9;
    const tLandPeak = 1.05;
    const tEnd = MAI_JUMP_DURATION;

    let crouchFactor = 0;
    let pushExtend = 0;
    let airEnvelope = 0;
    let airNormalizedV = 0;
    let landImpact = 0;

    if (jumpElapsed < tCrouchEnd) {
      // Phase 1 : Anticipation / flexion d'appel au sol
      crouchFactor = smootherstepC2(0, tCrouchEnd, jumpElapsed);
      // En descendant dans l'accroupissement, la poitrine monte légèrement par inertie puis se comprime en bas
      const crouchVel = Math.sin((jumpElapsed / tCrouchEnd) * Math.PI);
      analyticalBustBounceY = crouchVel * 0.008 - crouchFactor * 0.006;
      analyticalBustPitch = -crouchVel * 0.14 + crouchFactor * 0.1;
    } else if (jumpElapsed < tPushEnd) {
      // Phase 2 : Impulsion verticale explosive (triple extension hanches + genoux + chevilles)
      const uPush = smootherstepC2(tCrouchEnd, tPushEnd, jumpElapsed);
      crouchFactor = 1 - uPush;
      pushExtend = Math.sin(uPush * Math.PI);
      anklePlantarExtension = uPush * 0.38;
      // Forte accélération vers le haut -> la poitrine, les cheveux et le ruban sont tirés vers le bas
      analyticalBustBounceY = -pushExtend * 0.016;
      analyticalBustPitch = pushExtend * 0.26;
      analyticalHairWhip = -pushExtend * 0.28;
      analyticalSashWhip = -pushExtend * 0.32;
    } else if (jumpElapsed < tAirEnd) {
      // Phase 3 : Vol balistique parabolique y(u) = 4 * H_max * u * (1 - u)
      const uAir = (jumpElapsed - tPushEnd) / (tAirEnd - tPushEnd);
      const parabola = 4 * uAir * (1 - uAir);
      jumpLiftY = 0.24 * parabola;
      airEnvelope = Math.sin(uAir * Math.PI);
      airborneMask = smootherstepC2(0, 0.1, uAir) * (1 - smootherstepC2(0.9, 1.0, uAir));
      airNormalizedV = 1 - 2 * uAir; // +1 au décollage -> 0 à l'apogée -> -1 à l'atterrissage
      pushExtend = (1 - smootherstepC2(0, 0.24, uAir)) * 0.45;
      // Chevilles tendues (plantarflexion) au décollage et en fin de descente pour amortir pointe->talon
      anklePlantarExtension =
        (1 - smootherstepC2(0, 0.4, uAir)) * 0.42 +
        airEnvelope * 0.24 +
        smootherstepC2(0.65, 0.98, uAir) * 0.28;

      // En apesanteur (-g), la poitrine flotte légèrement vers le haut à l'apogée + oscillation libre
      const tauAir = jumpElapsed - tPushEnd;
      const freeAirOsc = Math.exp(-3.2 * tauAir) * Math.cos(16.5 * tauAir);
      analyticalBustBounceY = airEnvelope * 0.015 - freeAirOsc * 0.012;
      analyticalBustPitch = -airEnvelope * 0.22 + freeAirOsc * 0.18;
      analyticalHairWhip = -airNormalizedV * 0.36 * airEnvelope + airEnvelope * 0.2;
      analyticalSashWhip = -airNormalizedV * 0.4 * airEnvelope + airEnvelope * 0.26;
    } else {
      // Phase 4 & 5 : Impact de réception (0.90 -> 1.05s) + Rebond Jiggle sous-amorti multi-cycles (0.90 -> 1.48s)
      const tauLand = jumpElapsed - tAirEnd; // temps écoulé depuis le contact au sol (0 .. 0.58s)
      if (jumpElapsed < tLandPeak) {
        const uImpact = smootherstepC2(tAirEnd, tLandPeak, jumpElapsed);
        crouchFactor = 0.86 * uImpact;
        landImpact = uImpact;
      } else {
        const uRecover = smootherstepC2(tLandPeak, tEnd, jumpElapsed);
        crouchFactor = 0.86 * (1 - uRecover);
        landImpact = 1 - uRecover;
      }

      // Onde de choc sous-amortie réaliste à la réception : e^(-zeta * w * t) * sin(w_d * t)
      // 3.5 oscillations visibles sur la poitrine, la queue de cheval, le ruban et les hanches
      const decayBust = Math.exp(-5.2 * tauLand);
      const waveBustL = decayBust * Math.sin(22.0 * tauLand);
      analyticalBustBounceY = -waveBustL * 0.022;
      analyticalBustPitch = waveBustL * 0.34;
      analyticalHairWhip = -decayBust * Math.sin(17.5 * tauLand) * 0.36;
      analyticalSashWhip = -decayBust * Math.sin(18.5 * tauLand) * 0.4;
      analyticalHipBounce = -decayBust * Math.sin(19.0 * tauLand) * 0.016;
    }

    chestJumpScale = airEnvelope * 0.022 - crouchFactor * 0.014;
    jumpArcZ = crouchFactor * 0.018 + airEnvelope * 0.012;

    // 1. Colonne vertébrale & stabilisation du regard
    pelvisRx += crouchFactor * 0.14 - pushExtend * 0.08 - airEnvelope * 0.06;
    pelvisRz *= 1 - 0.75 * Math.max(crouchFactor, airEnvelope);

    waistRx += crouchFactor * 0.18 - pushExtend * 0.11 - airEnvelope * 0.09 + landImpact * 0.08;
    waistRz *= 1 - 0.75 * Math.max(crouchFactor, airEnvelope);

    chestRx += crouchFactor * 0.16 - pushExtend * 0.14 - airEnvelope * 0.12 + landImpact * 0.09;

    neckRx += -crouchFactor * 0.18 + pushExtend * 0.09 + airNormalizedV * 0.08 - landImpact * 0.08;
    headRx += -crouchFactor * 0.22 + pushExtend * 0.11 + airNormalizedV * 0.12 - landImpact * 0.11;

    // 2. Bras & éventail (armement arrière -> impulsion dynamique vers le haut -> équilibre aérien -> amorti)
    const armDriveUp = pushExtend * 0.55 + airEnvelope * 0.85;
    armRUpperRx += crouchFactor * 0.26 - armDriveUp * 0.42 + landImpact * 0.16;
    armRUpperRy += airEnvelope * 0.18 - crouchFactor * 0.1;
    armRUpperRz += -crouchFactor * 0.12 - armDriveUp * 0.28 - landImpact * 0.09;

    armRLowerRx += crouchFactor * 0.22 + armDriveUp * 0.34 - landImpact * 0.14;
    armRLowerRy += airEnvelope * 0.22;
    armRLowerRz += airEnvelope * 0.16 - crouchFactor * 0.08;

    armLUpperRx += crouchFactor * 0.32 - armDriveUp * 0.48 + landImpact * 0.18;
    armLUpperRy += -airEnvelope * 0.14 + crouchFactor * 0.08;
    armLUpperRz += crouchFactor * 0.14 + armDriveUp * 0.34 + landImpact * 0.1;

    armLLowerRx += crouchFactor * 0.28 + armDriveUp * 0.38 - landImpact * 0.14;
    armLLowerRy += -airEnvelope * 0.14;
    armLLowerRz += -airEnvelope * 0.14 + crouchFactor * 0.08;

    // 3. Cuisses & genoux (flexion coordonnée au sol, extension à l'impulsion, regroupement asymétrique en vol)
    const crouchHipAngle = -0.44 * crouchFactor + 0.16 * pushExtend;
    const crouchKneeAngle = 0.84 * crouchFactor - 0.22 * pushExtend;

    const airTuckL = airEnvelope * 0.52;
    const airTuckR = airEnvelope * 0.32;

    legLUpperRx = legLUpperRx * (1 - airborneMask) + crouchHipAngle - airTuckL * 0.72;
    legLLowerRx = legLLowerRx * (1 - airborneMask) + crouchKneeAngle + airTuckL * 1.38;
    legLUpperRz += crouchFactor * 0.045 + airEnvelope * 0.055;

    legRUpperRx = legRUpperRx * (1 - airborneMask) + crouchHipAngle - airTuckR * 0.65;
    legRLowerRx = legRLowerRx * (1 - airborneMask) + crouchKneeAngle + airTuckR * 1.25;
    legRUpperRz += -crouchFactor * 0.045 - airEnvelope * 0.055;
  }

  // ==========================================================================
  // C. ARTICULATION BIOMÉCANIQUE DES CHEVILLES & PIEDS (`footL` / `footR`)
  //    + IK D'ANCRAGE PLANTAIRE AU SOL
  // ==========================================================================
  const thighPitchL = pelvisRx + legLUpperRx;
  const shinPitchL = thighPitchL + legLLowerRx;
  const thighPitchR = pelvisRx + legRUpperRx;
  const shinPitchR = thighPitchR + legRLowerRx;

  // Au sol (airborneMask = 0), la cheville compense exactement l'inclinaison du tibia (-shinPitch)
  // pour garder la semelle du pied bien à plat sur le sol ! En vol, elle pointe (anklePlantarExtension).
  const groundContactWeight = 1 - airborneMask;
  const footLRx = -shinPitchL * groundContactWeight + anklePlantarExtension * 1.05;
  const footLRz = -pelvisRz * 0.5 * groundContactWeight;
  const footRRx = -shinPitchR * groundContactWeight + anklePlantarExtension * 0.92;
  const footRRz = -pelvisRz * 0.5 * groundContactWeight;

  // Raccourcissement vertical exact entre la hanche (Y=0.435H) et la cheville (Y=0.092H) :
  // L_pelvisToHip = 0.045, L_thigh = 0.193, L_shin = 0.150 (le pied sous la cheville reste à plat au sol !)
  const ankleRiseL =
    0.045 * (1 - Math.cos(pelvisRx)) +
    0.193 * (1 - Math.cos(thighPitchL)) +
    0.15 * (1 - Math.cos(shinPitchL));
  const ankleShiftZL =
    -0.045 * Math.sin(pelvisRx) - 0.193 * Math.sin(thighPitchL) - 0.15 * Math.sin(shinPitchL);

  const ankleRiseR =
    0.045 * (1 - Math.cos(pelvisRx)) +
    0.193 * (1 - Math.cos(thighPitchR)) +
    0.15 * (1 - Math.cos(shinPitchR));
  const ankleShiftZR =
    -0.045 * Math.sin(pelvisRx) - 0.193 * Math.sin(thighPitchR) - 0.15 * Math.sin(shinPitchR);

  const groundedAnkleRise = Math.min(ankleRiseL, ankleRiseR);
  const groundedAnkleShiftZ = 0.5 * (ankleShiftZL + ankleShiftZR);

  const rootDeltaX = -weightShift * 0.012 * groundContactWeight;
  const rootDeltaY = jumpLiftY - groundedAnkleRise * groundContactWeight + analyticalHipBounce;
  const rootDeltaZ = jumpArcZ - groundedAnkleShiftZ * groundContactWeight;

  // ==========================================================================
  // D. MOTEUR DE JIGGLE PHYSICS 3D (Ressort-Amortisseur Hooke + Damping)
  // ==========================================================================
  const rawDt = time - jiggle.lastTime;
  const isContinuousFrame = jiggle.initialized && rawDt > 0.0002 && rawDt < 0.15;

  if (isContinuousFrame) {
    const dt = rawDt;
    const rootVy = (rootDeltaY - jiggle.lastRootY) / dt;
    const rootAy = THREE.MathUtils.clamp((rootVy - jiggle.lastRootVy) / dt, -35, 35);
    const chestYawVel = THREE.MathUtils.clamp((chestRy - jiggle.lastChestYaw) / dt, -15, 15);
    const chestPitchVel = THREE.MathUtils.clamp((chestRx - jiggle.lastChestPitch) / dt, -15, 15);
    const headYawVel = THREE.MathUtils.clamp((headRy - jiggle.lastHeadYaw) / dt, -18, 18);
    const pelvisRollVel = THREE.MathUtils.clamp((pelvisRz - jiggle.lastPelvisRoll) / dt, -12, 12);

    jiggle.lastTime = time;
    jiggle.lastRootY = rootDeltaY;
    jiggle.lastRootVy = rootVy;
    jiggle.lastChestYaw = chestRy;
    jiggle.lastChestPitch = chestRx;
    jiggle.lastHeadYaw = headRy;
    jiggle.lastPelvisRoll = pelvisRz;

    // 1. Poitrine gauche (`bustL`) : fréquence naturelle vive (k=290, c=6.4 -> sous-amorti réaliste)
    stepJiggleSpring3D(
      jiggle.bustL,
      analyticalBustPitch + breath * 0.055,
      -chestRy * 0.25 + weightShift * 0.04,
      analyticalBustBounceY,
      -rootAy * 2.4 + chestPitchVel * 1.8,
      -chestYawVel * 2.1 - pelvisRollVel * 1.4,
      -rootAy * 0.22,
      290,
      6.4,
      dt,
      0.42,
    );

    // 2. Poitrine droite (`bustR`) : légèrement déphasée (k=305, c=6.6) et couplée aux gestes de l'éventail (bras droit)
    stepJiggleSpring3D(
      jiggle.bustR,
      analyticalBustPitch * 0.96 + breath * 0.055 + armRUpperRx * 0.12,
      -chestRy * 0.25 - weightShift * 0.04,
      analyticalBustBounceY * 0.96,
      -rootAy * 2.35 + chestPitchVel * 1.75,
      -chestYawVel * 2.0 + pelvisRollVel * 1.4,
      -rootAy * 0.21,
      305,
      6.6,
      dt,
      0.42,
    );

    // 3. Queue de cheval (`ponytail`) : pendule souple (k=195, c=4.8)
    stepJiggleSpring3D(
      jiggle.ponytail,
      0.03 + breeze1 * 0.06 + analyticalHairWhip,
      breeze2 * 0.07 - headRy * 0.24,
      breeze1 * 0.05 - headRz * 0.3,
      -rootAy * 2.1 - chestPitchVel * 1.5,
      -headYawVel * 2.4,
      -pelvisRollVel * 1.6,
      195,
      4.8,
      dt,
      0.52,
    );

    // 4. Ruban dorsal (`sash`) : tissu souple (k=210, c=5.2)
    stepJiggleSpring3D(
      jiggle.sash,
      0.035 + breeze2 * 0.065 + analyticalSashWhip,
      breeze1 * 0.055 - pelvisRy * 0.35,
      -weightShift * 0.05 + breeze2 * 0.045,
      -rootAy * 2.3,
      -chestYawVel * 1.5,
      -pelvisRollVel * 2.2,
      210,
      5.2,
      dt,
      0.52,
    );

    // 5. Bassin / Fessier (`hip`) : amorti élastique secondaire (k=260, c=7.0)
    stepJiggleSpring3D(
      jiggle.hip,
      analyticalHipBounce * 4.5,
      weightShiftVel * 0.025,
      -weightShift * 0.03,
      -rootAy * 1.4,
      0,
      -pelvisRollVel * 1.5,
      260,
      7.0,
      dt,
      0.25,
    );
  } else {
    // Initialisation ou saut temporel discret (ex. tests unitaires) : réponse analytique exacte
    jiggle.initialized = true;
    jiggle.lastTime = time;
    jiggle.lastRootY = rootDeltaY;
    jiggle.lastRootVy = 0;
    jiggle.lastChestYaw = chestRy;
    jiggle.lastChestPitch = chestRx;
    jiggle.lastHeadYaw = headRy;
    jiggle.lastPelvisRoll = pelvisRz;

    const breathBounce = breath * 0.065 + breathVel * 0.018;
    jiggle.bustL.x = analyticalBustPitch + breathBounce;
    jiggle.bustL.y = -chestRy * 0.22 + weightShift * 0.045;
    jiggle.bustL.z = analyticalBustBounceY + breath * 0.004;

    jiggle.bustR.x = analyticalBustPitch * 0.94 + breathBounce + armRUpperRx * 0.14;
    jiggle.bustR.y = -chestRy * 0.22 - weightShift * 0.045;
    jiggle.bustR.z = analyticalBustBounceY * 0.94 + breath * 0.004;

    jiggle.ponytail.x = 0.03 + breeze1 * 0.06 + analyticalHairWhip;
    jiggle.ponytail.y = breeze2 * 0.07 - headRy * 0.24;
    jiggle.ponytail.z = breeze1 * 0.052 - analyticalHairWhip * 0.35;

    jiggle.sash.x = 0.035 + breeze2 * 0.065 + analyticalSashWhip;
    jiggle.sash.y = breeze1 * 0.055 - pelvisRy * 0.35;
    jiggle.sash.z = -weightShift * 0.05 + breeze2 * 0.045;

    jiggle.hip.x = analyticalHipBounce * 4.5;
    jiggle.hip.y = weightShiftVel * 0.025;
    jiggle.hip.z = -weightShift * 0.03;
  }

  // ==========================================================================
  // E. APPLICATION AUX 20 OS DU SQUELETTE SEGMENTÉ
  // ==========================================================================
  _tmpScale.set(
    1 + breath * 0.008 + chestJumpScale * 0.4,
    1 + breath * 0.011 + chestJumpScale * 0.7,
    1 + breath * 0.014 + chestJumpScale,
  );
  rig.chest.scale.copy(_tmpScale);

  // Squash & Stretch élastique 3D + translation locale + rotation Jiggle sur la poitrine gauche et droite
  const bustLBasePos = basePositions.get(rig.bustL);
  if (bustLBasePos && rig.bustL !== rig.chest) {
    rig.bustL.position.set(
      bustLBasePos.x + jiggle.bustL.y * 0.012 * rigHeight,
      bustLBasePos.y + jiggle.bustL.z * 0.42 * rigHeight,
      bustLBasePos.z + Math.abs(jiggle.bustL.x) * 0.018 * rigHeight,
    );
    _tmpScale.set(
      1 - jiggle.bustL.z * 1.4,
      1 + jiggle.bustL.z * 2.2,
      1 + Math.abs(jiggle.bustL.x) * 0.22 + breath * 0.02,
    );
    rig.bustL.scale.copy(_tmpScale);
  }
  applyAdditiveBoneRotation(
    rig.bustL,
    baseQuats,
    jiggle.bustL.x,
    jiggle.bustL.y,
    jiggle.bustL.y * 0.65,
  );

  const bustRBasePos = basePositions.get(rig.bustR);
  if (bustRBasePos && rig.bustR !== rig.chest) {
    rig.bustR.position.set(
      bustRBasePos.x + jiggle.bustR.y * 0.012 * rigHeight,
      bustRBasePos.y + jiggle.bustR.z * 0.42 * rigHeight,
      bustRBasePos.z + Math.abs(jiggle.bustR.x) * 0.018 * rigHeight,
    );
    _tmpScale.set(
      1 - jiggle.bustR.z * 1.4,
      1 + jiggle.bustR.z * 2.2,
      1 + Math.abs(jiggle.bustR.x) * 0.22 + breath * 0.02,
    );
    rig.bustR.scale.copy(_tmpScale);
  }
  applyAdditiveBoneRotation(
    rig.bustR,
    baseQuats,
    jiggle.bustR.x,
    jiggle.bustR.y,
    -jiggle.bustR.y * 0.65,
  );

  applyAdditiveBoneRotation(
    rig.pelvis,
    baseQuats,
    pelvisRx + jiggle.hip.x * 0.35,
    pelvisRy + jiggle.hip.y,
    pelvisRz + jiggle.hip.z * 0.4,
  );
  applyAdditiveBoneRotation(rig.waist, baseQuats, waistRx, waistRy, waistRz);
  applyAdditiveBoneRotation(rig.chest, baseQuats, chestRx, chestRy, chestRz);
  applyAdditiveBoneRotation(rig.neck, baseQuats, neckRx, neckRy, neckRz);
  applyAdditiveBoneRotation(rig.head, baseQuats, headRx, headRy, headRz);

  applyAdditiveBoneRotation(rig.armRUpper, baseQuats, armRUpperRx, armRUpperRy, armRUpperRz);
  applyAdditiveBoneRotation(rig.armRLower, baseQuats, armRLowerRx, armRLowerRy, armRLowerRz);
  applyAdditiveBoneRotation(rig.armLUpper, baseQuats, armLUpperRx, armLUpperRy, armLUpperRz);
  applyAdditiveBoneRotation(rig.armLLower, baseQuats, armLLowerRx, armLLowerRy, armLLowerRz);

  applyAdditiveBoneRotation(rig.legLUpper, baseQuats, legLUpperRx, legLUpperRy, legLUpperRz);
  applyAdditiveBoneRotation(rig.legLLower, baseQuats, legLLowerRx, legLLowerRy, legLLowerRz);
  applyAdditiveBoneRotation(rig.footL, baseQuats, footLRx, 0, footLRz);

  applyAdditiveBoneRotation(rig.legRUpper, baseQuats, legRUpperRx, legRUpperRy, legRUpperRz);
  applyAdditiveBoneRotation(rig.legRLower, baseQuats, legRLowerRx, legRLowerRy, legRLowerRz);
  applyAdditiveBoneRotation(rig.footR, baseQuats, footRRx, 0, footRRz);

  applyAdditiveBoneRotation(
    rig.ponytail,
    baseQuats,
    jiggle.ponytail.x,
    jiggle.ponytail.y,
    jiggle.ponytail.z,
  );
  applyAdditiveBoneRotation(
    rig.sashBack,
    baseQuats,
    jiggle.sash.x,
    jiggle.sash.y,
    jiggle.sash.z,
  );

  rig.root.position.set(
    baseRootPos.x + rootDeltaX * rigHeight,
    baseRootPos.y + rootDeltaY * rigHeight,
    baseRootPos.z + rootDeltaZ * rigHeight,
  );
}



