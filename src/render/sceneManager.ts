import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { EffectComposer } from 'three/examples/jsm/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/examples/jsm/postprocessing/RenderPass.js';
import { SSAOPass } from 'three/examples/jsm/postprocessing/SSAOPass.js';
import { UnrealBloomPass } from 'three/examples/jsm/postprocessing/UnrealBloomPass.js';
import { OutputPass } from 'three/examples/jsm/postprocessing/OutputPass.js';
import type { ShaderPass } from 'three/examples/jsm/postprocessing/ShaderPass.js';
import type { GameOptions, GameState, Vec2, ZoneId } from '../game/types';
import { DUNGEONS } from '../data/dungeonsData';
import { DUNGEON_PALETTE } from '../art/palette';
import {
  createTiltShiftVignettePass,
  updateTiltShiftResolution,
} from './shaders/tiltShiftShader';
import { createHeatDistortionPass } from './shaders/heatDistortionShader';
import type { WeatherSnapshot } from './weatherSystem';
import { clearSpriteLight, setSpriteLight } from './spriteLighting';

const BASE_CAM_OFFSET_Y = 19;
const BASE_CAM_OFFSET_Z = 17.5;
const LOOK_OFFSET_Y = 0.5;
const LOOK_OFFSET_Z = -0.8;

const BASE_CAMERA_FOV = 38;
const FOV_COMPENSATION_ASPECT = 1.2;
const MAX_CAMERA_FOV = 62;
const SOFTWARE_RENDERER_PIXEL_RATIO = 0.5;
const MAX_HARDWARE_PIXEL_RATIO = 2;

export function computeResponsiveFov(aspect: number): number {
  if (!Number.isFinite(aspect) || aspect <= 0 || aspect >= FOV_COMPENSATION_ASPECT) {
    return BASE_CAMERA_FOV;
  }
  const halfBaseRad = THREE.MathUtils.degToRad(BASE_CAMERA_FOV * 0.5);
  const compensatedRad =
    2 * Math.atan((Math.tan(halfBaseRad) * FOV_COMPENSATION_ASPECT) / aspect);
  return Math.min(MAX_CAMERA_FOV, THREE.MathUtils.radToDeg(compensatedRad));
}

export function isSoftwareRendererName(rendererName: string): boolean {
  return /swiftshader|llvmpipe|software rasterizer|basic render driver|\bwarp\b/i.test(
    rendererName,
  );
}

const SHADOW_MAP_SIZE = 2048;
const SHADOW_EXTENT_GAMEPLAY = 28;
const SHADOW_EXTENT_TITLE = 52;
const MAX_ACTIVE_TORCH_LIGHTS = 8;

export interface ProjectedPoint {
  x: number;
  y: number;
  visible: boolean;
}

export type DynamicLightFlickerMode = 'torch' | 'lamp' | 'forge' | 'magic' | 'steady';

export interface TorchLightPosition {
  x: number;
  y: number;
  z: number;
  intensity?: number;
  distance?: number;
  outdoor?: boolean;
  color?: number;
  flickerMode?: DynamicLightFlickerMode;
}

export interface PostProcessingConfig {
  bloomThreshold?: number;
  bloomStrength?: number;
  bloomRadius?: number;
  ssaoEnabled?: boolean;
  ssaoStrength?: number;
  tiltShiftEnabled?: boolean;
  maxBlur?: number;
  vignetteStrength?: number;
}

interface DynamicTorchSlot {
  light: THREE.PointLight;
  assignedIndex: number;
}

interface TorchSpec {
  x: number;
  y: number;
  z: number;
  seed: number;
  intensity: number;
  distance: number;
  outdoor: boolean;
  colorHex: number | null;
  flickerMode: DynamicLightFlickerMode;
}

/**
 * SSAOPass calibré spécialement pour un diorama 2.5D :
 * - Exclut les sprites transparents / découpés (alphaTest / depthWrite:false) et les VFX
 *   du pass normal/profondeur afin d'éliminer tout halo rectangulaire noir autour des personnages/arbres.
 * - Remappe l'occlusion de contact avec une force subtile et une teinte fraîche diorama pour
 *   sculpter le relief des murs/pierres sans jamais assombrir la scène.
 */
export class DioramaSSAOPass extends SSAOPass {
  public readonly resolutionScale: number;
  public readonly usesBilateralBlur = true;
  private readonly hiddenDuringSsao: THREE.Object3D[] = [];
  private readonly walkStack: THREE.Object3D[] = [];
  private readonly bilateralTempTarget: THREE.WebGLRenderTarget;

  constructor(
    scene: THREE.Scene,
    camera: THREE.Camera,
    width: number,
    height: number,
    kernelSize = 16,
    resolutionScale = 0.5,
  ) {
    const clampedScale = THREE.MathUtils.clamp(resolutionScale, 0.25, 1.0);
    const scaledW = Math.max(1, Math.floor(width * clampedScale));
    const scaledH = Math.max(1, Math.floor(height * clampedScale));
    super(scene, camera, scaledW, scaledH, kernelSize);
    this.resolutionScale = clampedScale;

    this.kernelRadius = 2.6;
    this.minDistance = 0.0018;
    this.maxDistance = 0.045;

    // Cible intermédiaire demi-résolution pour le flou bilatéral séparable (H puis V)
    this.bilateralTempTarget = this.ssaoRenderTarget.clone();
    this.bilateralTempTarget.texture.minFilter = THREE.LinearFilter;
    this.bilateralTempTarget.texture.magFilter = THREE.LinearFilter;

    // Filtrage bilinéaire lisse pour l'upscaling 50 % -> 100 % sans aliasing ni halo
    if (this.blurRenderTarget?.texture) {
      this.blurRenderTarget.texture.minFilter = THREE.LinearFilter;
      this.blurRenderTarget.texture.magFilter = THREE.LinearFilter;
      this.blurRenderTarget.texture.needsUpdate = true;
    }

    // Remplace le box-blur uniforme 5×5 (25 taps aveugles) par un véritable flou bilatéral
    // séparable guidé par profondeur linéarisée + normales (2×9 taps = 18 taps, zéro halo de silhouette)
    const perspCam = camera as THREE.PerspectiveCamera;
    this.blurMaterial.uniforms.tDepth = { value: this.normalRenderTarget.depthTexture };
    this.blurMaterial.uniforms.tNormal = { value: this.normalRenderTarget.texture };
    this.blurMaterial.uniforms.uDirection = { value: new THREE.Vector2(1, 0) };
    this.blurMaterial.uniforms.cameraNear = { value: perspCam.near ?? 0.1 };
    this.blurMaterial.uniforms.cameraFar = { value: perspCam.far ?? 500 };
    this.blurMaterial.uniforms.uDepthSharpness = { value: 180.0 };
    this.blurMaterial.fragmentShader = /* glsl */ `
      precision highp float;
      uniform sampler2D tDiffuse;
      uniform highp sampler2D tDepth;
      uniform highp sampler2D tNormal;
      uniform vec2 resolution;
      uniform vec2 uDirection;
      uniform float cameraNear;
      uniform float cameraFar;
      uniform float uDepthSharpness;
      varying vec2 vUv;

      #include <packing>

      float getLinearDepth(const in vec2 uv) {
        float fragZ = texture2D(tDepth, uv).x;
        float viewZ = perspectiveDepthToViewZ(fragZ, cameraNear, cameraFar);
        return viewZToOrthographicDepth(viewZ, cameraNear, cameraFar);
      }

      void accumulateTap(
        const in vec2 tapUv,
        const in float spatialW,
        const in float centerDepth,
        const in vec3 centerNormal,
        inout float sum,
        inout float weightSum
      ) {
        vec2 clampedUv = clamp(tapUv, vec2(0.0), vec2(1.0));
        float d = getLinearDepth(clampedUv);
        vec3 n = unpackRGBToNormal(texture2D(tNormal, clampedUv).xyz);
        float depthDiff = abs(centerDepth - d) * uDepthSharpness;
        float normalW = pow(max(0.0, dot(centerNormal, n)), 4.0);
        float w = spatialW * exp(-depthDiff * depthDiff) * (0.15 + 0.85 * normalW);
        sum += texture2D(tDiffuse, clampedUv).r * w;
        weightSum += w;
      }

      void main() {
        float centerAo = texture2D(tDiffuse, vUv).r;
        float centerRawDepth = texture2D(tDepth, vUv).x;
        if (centerRawDepth >= 0.9999) {
          gl_FragColor = vec4(1.0);
          return;
        }
        float centerDepth = getLinearDepth(vUv);
        vec3 centerNormal = unpackRGBToNormal(texture2D(tNormal, vUv).xyz);
        vec2 stepUv = uDirection / max(resolution, vec2(1.0));

        // Noyau gaussien 9 taps (-4..+4) pondéré par proximité profondeur & normale (flou bilatéral)
        float sum = centerAo * 0.227027;
        float weightSum = 0.227027;

        accumulateTap(vUv + stepUv * 1.0, 0.1945946, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv - stepUv * 1.0, 0.1945946, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv + stepUv * 2.0, 0.1216216, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv - stepUv * 2.0, 0.1216216, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv + stepUv * 3.0, 0.054054, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv - stepUv * 3.0, 0.054054, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv + stepUv * 4.0, 0.016216, centerDepth, centerNormal, sum, weightSum);
        accumulateTap(vUv - stepUv * 4.0, 0.016216, centerDepth, centerNormal, sum, weightSum);

        float filtered = sum / max(weightSum, 0.0001);
        gl_FragColor = vec4(vec3(filtered), 1.0);
      }
    `;
    this.blurMaterial.needsUpdate = true;

    // Remplace le shader de composition pour contrôler finement la force & le plancher d'AO
    this.copyMaterial.uniforms.uAoStrength = { value: 0.48 };
    this.copyMaterial.uniforms.uAoFloor = { value: 0.46 };
    this.copyMaterial.fragmentShader = /* glsl */ `
      precision highp float;
      uniform sampler2D tDiffuse;
      uniform float opacity;
      uniform float uAoStrength;
      uniform float uAoFloor;
      varying vec2 vUv;
      void main() {
        float ao = texture2D(tDiffuse, vUv).r;
        float remapped = mix(uAoFloor, 1.0, ao);
        float factor = mix(1.0, remapped, uAoStrength);
        // Légère teinte fraîche dans les creux diorama (évite les ombres grises ternes)
        vec3 tint = mix(vec3(0.89, 0.91, 0.98), vec3(1.0), factor);
        gl_FragColor = vec4(tint * factor, opacity);
      }
    `;
    this.copyMaterial.needsUpdate = true;
  }

  public override render(
    renderer: THREE.WebGLRenderer,
    writeBuffer: THREE.WebGLRenderTarget,
    readBuffer: THREE.WebGLRenderTarget,
  ): void {
    // 1. Passe normales + profondeur à 50 % de résolution (objets opaques uniquement)
    this.overrideVisibility();
    this.renderOverride(renderer, this.normalMaterial, this.normalRenderTarget, 0x7777ff, 1.0);
    this.restoreVisibility();

    // 2. Calcul SSAO à 50 % de résolution
    this.ssaoMaterial.uniforms['kernelRadius'].value = this.kernelRadius;
    this.ssaoMaterial.uniforms['minDistance'].value = this.minDistance;
    this.ssaoMaterial.uniforms['maxDistance'].value = this.maxDistance;
    this.renderPass(renderer, this.ssaoMaterial, this.ssaoRenderTarget);

    // 3. Flou bilatéral séparable 2 passes (Horizontal -> Vertical) préservant les arêtes
    const perspCam = this.camera as THREE.PerspectiveCamera;
    this.blurMaterial.uniforms['cameraNear'].value = perspCam.near ?? 0.1;
    this.blurMaterial.uniforms['cameraFar'].value = perspCam.far ?? 500;
    this.blurMaterial.uniforms['tDepth'].value = this.normalRenderTarget.depthTexture;
    this.blurMaterial.uniforms['tNormal'].value = this.normalRenderTarget.texture;

    this.blurMaterial.uniforms['tDiffuse'].value = this.ssaoRenderTarget.texture;
    this.blurMaterial.uniforms['uDirection'].value.set(1, 0);
    this.renderPass(renderer, this.blurMaterial, this.bilateralTempTarget);

    this.blurMaterial.uniforms['tDiffuse'].value = this.bilateralTempTarget.texture;
    this.blurMaterial.uniforms['uDirection'].value.set(0, 1);
    this.renderPass(renderer, this.blurMaterial, this.blurRenderTarget);

    // 4. Composition & upscaling bilinéaire sur le buffer principal
    const target = (this.renderToScreen ? null : readBuffer) as unknown as THREE.WebGLRenderTarget;
    switch (this.output) {
      case SSAOPass.OUTPUT.SSAO:
        this.copyMaterial.uniforms['tDiffuse'].value = this.ssaoRenderTarget.texture;
        this.copyMaterial.blending = THREE.NoBlending;
        this.renderPass(renderer, this.copyMaterial, target);
        break;
      case SSAOPass.OUTPUT.Blur:
        this.copyMaterial.uniforms['tDiffuse'].value = this.blurRenderTarget.texture;
        this.copyMaterial.blending = THREE.NoBlending;
        this.renderPass(renderer, this.copyMaterial, target);
        break;
      case SSAOPass.OUTPUT.Depth:
        this.renderPass(renderer, this.depthRenderMaterial, target);
        break;
      case SSAOPass.OUTPUT.Normal:
        this.copyMaterial.uniforms['tDiffuse'].value = this.normalRenderTarget.texture;
        this.copyMaterial.blending = THREE.NoBlending;
        this.renderPass(renderer, this.copyMaterial, target);
        break;
      case SSAOPass.OUTPUT.Default:
      default:
        this.copyMaterial.uniforms['tDiffuse'].value = this.blurRenderTarget.texture;
        this.copyMaterial.blending = THREE.CustomBlending;
        this.renderPass(renderer, this.copyMaterial, target);
        break;
    }
    void writeBuffer;
  }

  public override setSize(width: number, height: number): void {
    const scaledW = Math.max(1, Math.floor(width * this.resolutionScale));
    const scaledH = Math.max(1, Math.floor(height * this.resolutionScale));
    super.setSize(scaledW, scaledH);
    this.bilateralTempTarget.setSize(scaledW, scaledH);
    if (this.ssaoMaterial?.uniforms?.['cameraProjectionMatrix']) {
      this.ssaoMaterial.uniforms['cameraProjectionMatrix'].value.copy(
        (this.camera as THREE.PerspectiveCamera).projectionMatrix,
      );
      this.ssaoMaterial.uniforms['cameraInverseProjectionMatrix'].value.copy(
        (this.camera as THREE.PerspectiveCamera).projectionMatrixInverse,
      );
    }
  }

  public override dispose(): void {
    this.bilateralTempTarget.dispose();
    super.dispose();
  }

  public getEffectiveResolution(): { width: number; height: number } {
    return { width: this.width, height: this.height };
  }

  public setAoStrength(strength: number): void {
    if (this.copyMaterial.uniforms.uAoStrength) {
      this.copyMaterial.uniforms.uAoStrength.value = THREE.MathUtils.clamp(strength, 0, 1);
    }
  }

  private shouldExclude(obj: THREE.Object3D): boolean {
    const ud = obj.userData;
    if (ud && ud.skipSSAO === true) return true;

    const mesh = obj as THREE.Mesh;
    if (!mesh.isMesh) {
      return Boolean(
        (obj as THREE.Points).isPoints ||
          (obj as THREE.Line).isLine ||
          (obj as THREE.Sprite).isSprite,
      );
    }

    const material = mesh.material;
    if (!material) return false;

    if (Array.isArray(material)) {
      if (!obj.matrixAutoUpdate && ud && ud._ssaoArrMat === material) {
        return ud._ssaoArrExclude as boolean;
      }
      let exclude = false;
      for (let i = 0; i < material.length; i++) {
        const mat = material[i];
        if (mat.transparent || mat.alphaTest > 0 || mat.depthWrite === false) {
          exclude = true;
          break;
        }
      }
      if (!obj.matrixAutoUpdate && ud) {
        ud._ssaoArrMat = material;
        ud._ssaoArrExclude = exclude;
      }
      return exclude;
    }

    return Boolean(
      material.transparent || material.alphaTest > 0 || material.depthWrite === false,
    );
  }

  // Appelé dynamiquement par SSAOPass.render() — parcours itératif sans allocation,
  // coupe immédiatement les sous-arbres déjà invisibles, exclus (skipSSAO) ou purement squelettiques (THREE.Bone).
  public overrideVisibility(): void {
    const hidden = this.hiddenDuringSsao;
    const stack = this.walkStack;
    hidden.length = 0;
    stack.length = 0;

    if (!this.scene.visible) return;
    stack.push(this.scene);

    while (stack.length > 0) {
      const obj = stack.pop()!;
      if (!obj.visible) continue;
      if (obj !== this.scene && this.shouldExclude(obj)) {
        obj.visible = false;
        hidden.push(obj);
        continue;
      }
      const children = obj.children;
      for (let i = children.length - 1; i >= 0; i--) {
        const child = children[i];
        if (child.visible && !(child as THREE.Bone).isBone) {
          stack.push(child);
        }
      }
    }
  }

  // Appelé dynamiquement par SSAOPass.render()
  public restoreVisibility(): void {
    const hidden = this.hiddenDuringSsao;
    for (let i = 0; i < hidden.length; i++) {
      hidden[i].visible = true;
    }
    hidden.length = 0;
  }
}

export class SceneManager {
  public readonly scene: THREE.Scene;
  public readonly camera: THREE.PerspectiveCamera;
  public readonly renderer: THREE.WebGLRenderer;
  public readonly domElement: HTMLCanvasElement;

  private readonly container: HTMLElement;
  private readonly ambientLight: THREE.AmbientLight;
  private readonly dirLight: THREE.DirectionalLight;
  private readonly hemiLight: THREE.HemisphereLight;
  private readonly dirLightOffset = new THREE.Vector3(26, 42, 22);
  private readonly sunDirection = new THREE.Vector3(26, 42, 22).normalize();
  private readonly overworldBgColor = new THREE.Color(0x1b5e85);
  private readonly overworldFog = new THREE.Fog(0x216b94, 115, 265);
  private currentShadowExtent = SHADOW_EXTENT_GAMEPLAY;

  // Environnement IBL PMREM procédural pour reflets PBR réels sur armures/lames/métaux
  private envRenderTarget: THREE.WebGLRenderTarget | null = null;

  // Pipeline Post-Processing (EffectComposer)
  private composer: EffectComposer | null = null;
  private composerTarget: THREE.WebGLRenderTarget | null = null;
  private renderPass: RenderPass | null = null;
  private ssaoPass: DioramaSSAOPass | null = null;
  private bloomPass: UnrealBloomPass | null = null;
  private tiltShiftPass: ShaderPass | null = null;
  private heatDistortionPass: ShaderPass | null = null;
  private outputPass: OutputPass | null = null;
  private postProcessingActive = false;

  // Pool de PointLights dynamiques scintillantes pour les torches de donjons
  private readonly torchGroup = new THREE.Group();
  private readonly torchPool: DynamicTorchSlot[] = [];
  private torchSpecs: TorchSpec[] = [];
  private readonly nearestTorchIndices = new Int32Array(MAX_ACTIVE_TORCH_LIGHTS);
  private readonly nearestTorchDistanceSq = new Float32Array(MAX_ACTIVE_TORCH_LIGHTS);
  private torchWarmColor = new THREE.Color(0xff9f40);
  private torchHotColor = new THREE.Color(0xffc96b);
  private torchEmberColor = new THREE.Color(0xff6b24);
  private readonly torchColorScratch = new THREE.Color();
  private torchBaseIntensity = 8.5;
  private outdoorLampBrightness = 0;

  private readonly raycaster = new THREE.Raycaster();
  private readonly groundPlane = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0);
  private readonly pointerNdc = new THREE.Vector2();
  private readonly rayHit = new THREE.Vector3();
  private readonly projVec = new THREE.Vector3();
  private readonly tempVec = new THREE.Vector3();

  private readonly camPos = new THREE.Vector3(0, BASE_CAM_OFFSET_Y, 24 + BASE_CAM_OFFSET_Z);
  private readonly camLookAt = new THREE.Vector3(0, LOOK_OFFSET_Y, 24 + LOOK_OFFSET_Z);
  private currentZoom = 1.0;
  private maritimeLeadX = 0;
  private maritimeLeadZ = 0;
  private titleOrbitAngle = 0.35;
  private internalShake = 0;
  private shakeClock = 0;
  private effectTime = 0;
  private lastCameraDt = 0.016;
  private updatedSinceLastRender = false;
  private activeLightingZone: ZoneId | null = null;
  private readonly isSoftwareRenderer: boolean;
  private cameraInitialized = false;
  private lastScreen: GameState['screen'] | null = null;
  private heatDistortionNormalMap: THREE.Texture | null = null;
  private viewportWidth = 1;
  private viewportHeight = 1;
  private activePixelRatio = 1;
  private lastShadowSnapX = Number.NaN;
  private lastShadowSnapZ = Number.NaN;
  private lastShadowOffX = Number.NaN;
  private lastShadowOffY = Number.NaN;
  private lastShadowOffZ = Number.NaN;

  // File d'attente de pré-upload GPU progressif (`renderer.initTexture`) pour éliminer les micro-freezes
  private readonly warmedTextures = new WeakSet<THREE.Texture>();
  private readonly queuedTextures = new WeakSet<THREE.Texture>();
  private readonly textureWarmupQueue: THREE.Texture[] = [];
  private warmedTextureCount = 0;

  private readonly boundResize: () => void;

  constructor(container: HTMLElement) {
    this.container = container;

    const width = Math.max(1, container.clientWidth || window.innerWidth);
    const height = Math.max(1, container.clientHeight || window.innerHeight);
    this.viewportWidth = width;
    this.viewportHeight = height;

    this.scene = new THREE.Scene();

    const aspect = width / height;
    this.camera = new THREE.PerspectiveCamera(
      computeResponsiveFov(aspect),
      aspect,
      0.5,
      300,
    );
    this.camera.position.copy(this.camPos);
    this.camera.lookAt(this.camLookAt);

    this.renderer = new THREE.WebGLRenderer({
      antialias: true,
      powerPreference: 'high-performance',
    });
    const gl = this.renderer.getContext();
    const debugInfo = gl.getExtension('WEBGL_debug_renderer_info') as
      | { UNMASKED_RENDERER_WEBGL: number }
      | null;
    const rendererName = debugInfo
      ? String(gl.getParameter(debugInfo.UNMASKED_RENDERER_WEBGL))
      : '';
    this.isSoftwareRenderer = isSoftwareRendererName(rendererName);

    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.05;
    this.renderer.shadowMap.enabled = !this.isSoftwareRenderer;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;

    const pixelRatio = this.getPixelRatio();
    this.activePixelRatio = pixelRatio;
    this.renderer.setPixelRatio(pixelRatio);
    this.renderer.setSize(width, height);

    this.domElement = this.renderer.domElement;
    this.domElement.style.width = '100%';
    this.domElement.style.height = '100%';
    this.domElement.style.display = 'block';
    container.appendChild(this.domElement);

    // Éclairage Diorama calibré pour ombres douces réalistes + ACES Filmic + Bloom sélectif
    this.ambientLight = new THREE.AmbientLight(0xfff4e0, 0.28);
    this.hemiLight = new THREE.HemisphereLight(0xb4e2ff, 0x637a3f, 0.32);

    this.dirLight = new THREE.DirectionalLight(0xffe5ba, 1.55);
    this.dirLight.position.copy(this.dirLightOffset);
    this.dirLight.castShadow = true;
    this.dirLight.shadow.mapSize.set(SHADOW_MAP_SIZE, SHADOW_MAP_SIZE);
    this.dirLight.shadow.camera.near = 2;
    this.dirLight.shadow.camera.far = 140;
    this.dirLight.shadow.camera.left = -SHADOW_EXTENT_GAMEPLAY;
    this.dirLight.shadow.camera.right = SHADOW_EXTENT_GAMEPLAY;
    this.dirLight.shadow.camera.top = SHADOW_EXTENT_GAMEPLAY;
    this.dirLight.shadow.camera.bottom = -SHADOW_EXTENT_GAMEPLAY;
    this.dirLight.shadow.bias = -0.0004;
    this.dirLight.shadow.normalBias = 0.035;
    this.dirLight.shadow.radius = 2.4;
    this.dirLight.shadow.camera.updateProjectionMatrix();

    this.scene.add(this.ambientLight);
    this.scene.add(this.hemiLight);
    this.scene.add(this.dirLight);
    this.scene.add(this.dirLight.target);

    // Groupe dédié aux sources lumineuses dynamiques réelles (torches, lampadaires, forge, portails, cristaux)
    this.torchGroup.name = 'DynamicWorldLights';
    this.scene.add(this.torchGroup);

    // Environnement IBL PMREM (RoomEnvironment) pour des reflets spéculaires réalistes sur métaux & armures
    try {
      const pmrem = new THREE.PMREMGenerator(this.renderer);
      const roomEnv = new RoomEnvironment();
      this.envRenderTarget = pmrem.fromScene(roomEnv, 0.04);
      this.scene.environment = this.envRenderTarget.texture;
      this.scene.environmentIntensity = 0.55;
      roomEnv.dispose();
      pmrem.dispose();
    } catch {
      this.envRenderTarget = null;
    }

    this.setZoneLighting('overworld');
    if (!this.isSoftwareRenderer) {
      this.initPostProcessing(width, height, pixelRatio);
    }

    this.boundResize = () => this.resize();
    window.addEventListener('resize', this.boundResize);
  }

  private initPostProcessing(width: number, height: number, pixelRatio: number): void {
    try {
      const gl = this.renderer.getContext();
      const isWebGL2 = this.renderer.capabilities.isWebGL2;
      const hasFloatColorBuffer =
        isWebGL2 && Boolean(gl.getExtension('EXT_color_buffer_float'));
      const hasHalfFloatColorBuffer =
        hasFloatColorBuffer || Boolean(gl.getExtension('EXT_color_buffer_half_float'));

      // Sans render-target HalfFloat (contexte WebGL1 très limité), fallback gracieux sur rendu direct
      if (!hasHalfFloatColorBuffer) {
        this.postProcessingActive = false;
        return;
      }

      const effW = Math.max(1, Math.floor(width * pixelRatio));
      const effH = Math.max(1, Math.floor(height * pixelRatio));
      const samples = hasFloatColorBuffer
        ? Math.min(4, this.renderer.capabilities.maxSamples || 0)
        : 0;

      const rt = new THREE.WebGLRenderTarget(width, height, {
        type: THREE.HalfFloatType,
        samples,
      });
      rt.texture.name = 'DioramaComposer.rt1';
      this.composerTarget = rt;

      const composer = new EffectComposer(this.renderer, rt);
      composer.setPixelRatio(pixelRatio);
      composer.setSize(width, height);

      // 1. RenderPass principal (HDR linéaire + ombres PCFSoft 2048×2048)
      const renderPass = new RenderPass(this.scene, this.camera);
      composer.addPass(renderPass);
      this.renderPass = renderPass;

      // 2. SSAOPass calibré diorama à 50 % de résolution (4× moins de pixels + upscaling bilinéaire lisse)
      if (isWebGL2) {
        try {
          const ssaoPass = new DioramaSSAOPass(this.scene, this.camera, effW, effH, 16, 0.5);
          ssaoPass.output = SSAOPass.OUTPUT.Default;
          composer.addPass(ssaoPass);
          this.ssaoPass = ssaoPass;
        } catch {
          this.ssaoPass = null;
        }
      }

      // 3. UnrealBloomPass sélectif (seules les sources magiques/HDR > 0.90 brillent en douceur)
      const bloomPass = new UnrealBloomPass(
        new THREE.Vector2(effW, effH),
        0.34,
        0.38,
        0.90,
      );
      composer.addPass(bloomPass);
      this.bloomPass = bloomPass;

      // 4. Tilt-Shift (effet maquette miniature) + Vignette cinématographique douce
      const tiltShiftPass = createTiltShiftVignettePass({
        focusY: 0.48,
        focusWidth: 0.24,
        falloff: 0.28,
        maxBlur: 3.4,
        vignetteStrength: 0.24,
        vignetteRadius: 0.76,
        saturation: 1.04,
      });
      updateTiltShiftResolution(tiltShiftPass, effW, effH);
      composer.addPass(tiltShiftPass);
      this.tiltShiftPass = tiltShiftPass;

      // 4b. Distorsion thermique CC0 (`heat_distortion_normal.png`, active uniquement pendant intro/P2/onde Drak-Miaou)
      const heatDistortionPass = createHeatDistortionPass();
      composer.addPass(heatDistortionPass);
      this.heatDistortionPass = heatDistortionPass;

      // 5. OutputPass : ACESFilmicToneMapping (exposure 1.05) + transfert sRGB final
      const outputPass = new OutputPass();
      composer.addPass(outputPass);
      this.outputPass = outputPass;

      this.composer = composer;
      this.postProcessingActive = true;
    } catch {
      this.disposePostProcessing();
      this.postProcessingActive = false;
    }
  }

  private disposePostProcessing(): void {
    if (this.ssaoPass) {
      const disposableSsao = this.ssaoPass as unknown as { dispose?: () => void };
      disposableSsao.dispose?.();
      this.ssaoPass = null;
    }
    this.bloomPass?.dispose();
    this.bloomPass = null;
    this.tiltShiftPass?.dispose();
    this.tiltShiftPass = null;
    this.heatDistortionPass?.dispose();
    this.heatDistortionPass = null;
    this.outputPass?.dispose();
    this.outputPass = null;
    this.renderPass?.dispose();
    this.renderPass = null;
    this.composer?.dispose();
    this.composer = null;
    this.composerTarget?.dispose();
    this.composerTarget = null;
    this.postProcessingActive = false;
  }

  public getMaxAnisotropy(): number {
    return this.renderer.capabilities.getMaxAnisotropy();
  }

  public getSunDirection(): THREE.Vector3 {
    return this.sunDirection.clone();
  }

  public getCameraFocusPosition(out: THREE.Vector3): THREE.Vector3 {
    return out.copy(this.camLookAt);
  }

  public getCameraFocusDistance(): number {
    return Math.max(18, this.camPos.distanceTo(this.camLookAt));
  }

  public getFogNear(): number {
    return this.scene.fog instanceof THREE.Fog ? this.scene.fog.near : 115;
  }

  public getFogFar(): number {
    return this.scene.fog instanceof THREE.Fog ? this.scene.fog.far : 265;
  }

  /**
   * Applique en temps réel l'éclairage, la couleur de ciel, la direction solaire/lunaire
   * et le brouillard du système météo / cycle jour-nuit sur tout l'overworld (0 allocation/frame).
   * Ne modifie jamais les donjons souterrains.
   */
  public applyOverworldAtmosphere(weather: WeatherSnapshot, isOverworld: boolean): void {
    if (!isOverworld) return;

    if (this.scene.background !== this.overworldBgColor) {
      this.scene.background = this.overworldBgColor;
    }
    if (this.scene.fog !== this.overworldFog) {
      this.scene.fog = this.overworldFog;
    }

    const focusDist = this.getCameraFocusDistance();
    this.overworldBgColor.copy(weather.fogColor);
    this.overworldFog.color.copy(weather.fogColor);
    this.overworldFog.near = focusDist + weather.fogNearOffset;
    this.overworldFog.far = Math.max(
      this.overworldFog.near + 20,
      focusDist + weather.fogFarOffset,
    );

    this.ambientLight.color.copy(weather.ambientColor);
    this.ambientLight.intensity = weather.ambientIntensity;

    this.hemiLight.color.copy(weather.hemiSkyColor);
    this.hemiLight.groundColor.copy(weather.hemiGroundColor);
    this.hemiLight.intensity = weather.hemiIntensity;

    this.dirLight.color.copy(weather.dirLightColor);
    this.dirLight.intensity = weather.dirLightIntensity;
    this.dirLightOffset.copy(weather.dirLightOffset);
    this.sunDirection.copy(weather.sunDirection);
    this.outdoorLampBrightness = THREE.MathUtils.clamp(
      Math.max(
        weather.nightFactor * 0.98,
        weather.sunsetFactor * 0.56,
        weather.dawnFactor * 0.40,
        weather.fogIntensity * 0.56,
        weather.stormIntensity * 0.94,
      ),
      0,
      1,
    );

    // Assombrit fortement l'ambiance en tempête (exposition + IBL) tout en laissant les éclairs et lanternes percer
    const stormDarkFactor = THREE.MathUtils.clamp(
      weather.stormIntensity * (1 - weather.lightningFlash * 0.85),
      0,
      1,
    );
    this.renderer.toneMappingExposure = THREE.MathUtils.lerp(1.05, 0.72, stormDarkFactor);

    // Adapte l'intensité IBL à la luminosité réelle du ciel (reflets très réduits la nuit et sous l'orage)
    if (this.scene.environment) {
      this.scene.environmentIntensity = THREE.MathUtils.lerp(
        0.58,
        0.06,
        THREE.MathUtils.clamp(
          weather.nightFactor * 0.94 + stormDarkFactor * 0.82,
          0,
          1,
        ),
      );
    }

    // Maintient les ombres alignées sur la nouvelle position solaire/lunaire
    this.updateShadowFollow(this.camLookAt.x, this.camLookAt.z, this.currentShadowExtent);
  }

  public isPostProcessingEnabled(): boolean {
    return this.postProcessingActive && this.composer !== null;
  }

  public isSsaoEnabled(): boolean {
    return Boolean(this.ssaoPass && this.ssaoPass.enabled);
  }

  private getPixelRatio(): number {
    return Math.min(
      window.devicePixelRatio || 1,
      this.isSoftwareRenderer ? SOFTWARE_RENDERER_PIXEL_RATIO : MAX_HARDWARE_PIXEL_RATIO,
    );
  }

  /**
   * Permet d'ajuster dynamiquement le post-processing (QA / calibration live).
   */
  public setPostProcessingOptions(config: PostProcessingConfig): void {
    if (this.bloomPass) {
      if (config.bloomThreshold !== undefined) this.bloomPass.threshold = config.bloomThreshold;
      if (config.bloomStrength !== undefined) this.bloomPass.strength = config.bloomStrength;
      if (config.bloomRadius !== undefined) this.bloomPass.radius = config.bloomRadius;
    }
    if (this.ssaoPass) {
      if (config.ssaoEnabled !== undefined) this.ssaoPass.enabled = config.ssaoEnabled;
      if (config.ssaoStrength !== undefined) this.ssaoPass.setAoStrength(config.ssaoStrength);
    }
    if (this.tiltShiftPass) {
      if (config.tiltShiftEnabled !== undefined) {
        this.tiltShiftPass.enabled = config.tiltShiftEnabled;
      }
      if (config.maxBlur !== undefined && this.tiltShiftPass.uniforms.uMaxBlur) {
        this.tiltShiftPass.uniforms.uMaxBlur.value = config.maxBlur;
      }
      if (
        config.vignetteStrength !== undefined &&
        this.tiltShiftPass.uniforms.uVignetteStrength
      ) {
        this.tiltShiftPass.uniforms.uVignetteStrength.value = config.vignetteStrength;
      }
    }
  }

  /** Indique si WebGL tourne sur un rasterizer logiciel (SwiftShader/llvmpipe). */
  public get isSoftwareGl(): boolean {
    return this.isSoftwareRenderer;
  }

  /**
   * Pré-compile les shaders de la scène active via `compileAsync` (KHR_parallel_shader_compile)
   * si disponible afin d'éviter tout freeze PC. Ignoré sur rasterizer logiciel.
   */
  public compileShadersAsync(): void {
    if (this.isSoftwareRenderer) return;
    try {
      const rendererAny = this.renderer as THREE.WebGLRenderer & {
        compileAsync?: (scene: THREE.Object3D, camera: THREE.Camera) => Promise<THREE.Object3D>;
      };
      if (typeof rendererAny.compileAsync === 'function') {
        void rendererAny.compileAsync(this.scene, this.camera).catch(() => {
          // Ignore en environnement headless
        });
      } else {
        this.renderer.compile(this.scene, this.camera);
      }
    } catch {
      // Silencieux en environnement headless
    }
  }

  /**
   * Applique le profil de qualité PC (`ultra | high | medium | performance`)
   * et les interrupteurs individuels (`bloomEnabled`, `ssaoEnabled`, `tiltShiftEnabled`).
   * Sur GPU dédié PC : Ultra active tous les effets sans perte graphique ;
   * sur SwiftShader (headless) : reste protégé pour garantir la réactivité.
   */
  public applyGraphicsOptions(options: GameOptions): void {
    const preset = options.graphicsQuality ?? 'ultra';
    const dpr = typeof window !== 'undefined' ? window.devicePixelRatio || 1 : 1;

    if (!this.isSoftwareRenderer) {
      const targetPixelRatio =
        preset === 'ultra'
          ? Math.min(dpr, MAX_HARDWARE_PIXEL_RATIO)
          : preset === 'high'
            ? Math.min(dpr, 1.5)
            : preset === 'medium'
              ? Math.min(dpr, 1.25)
              : 1.0;
      const ratioChanged = Math.abs(targetPixelRatio - this.activePixelRatio) > 0.001;
      if (ratioChanged) {
        this.activePixelRatio = targetPixelRatio;
        this.renderer.setPixelRatio(targetPixelRatio);
      }
      this.renderer.shadowMap.enabled = preset !== 'performance';
      this.dirLight.castShadow = preset !== 'performance';

      const wantBloom = options.bloomEnabled !== false && preset !== 'performance';
      const wantSsao =
        options.ssaoEnabled !== false && (preset === 'ultra' || preset === 'high');
      const wantTiltShift =
        options.tiltShiftEnabled !== false && preset !== 'performance';

      if (this.bloomPass) {
        this.bloomPass.enabled = wantBloom;
        this.bloomPass.strength =
          preset === 'ultra' ? 0.34 : preset === 'high' ? 0.28 : 0.22;
      }
      if (this.ssaoPass) {
        this.ssaoPass.enabled = wantSsao;
        this.ssaoPass.setAoStrength(preset === 'ultra' ? 0.44 : 0.34);
      }
      if (this.tiltShiftPass) {
        this.tiltShiftPass.enabled = wantTiltShift;
      }
      if (ratioChanged) {
        this.resize();
      }
    } else {
      // Sur rasterizer logiciel, on conserve les passes coûteuses désactivées
      if (this.bloomPass) this.bloomPass.enabled = false;
      if (this.ssaoPass) this.ssaoPass.enabled = false;
      if (this.tiltShiftPass) this.tiltShiftPass.enabled = false;
    }
  }

  /**
   * Contrôle la passe de distorsion thermique CC0 (`heat_distortion_normal.png`)
   * utilisée durant l'intro, la Phase 2 et les ondes de Drak-Miaou.
   */
  public setHeatDistortion(intensity: number, normalMap?: THREE.Texture): void {
    if (normalMap) {
      this.heatDistortionNormalMap = normalMap;
    }
    if (!this.heatDistortionPass) return;

    if (this.heatDistortionNormalMap && this.heatDistortionPass.uniforms.uNormalMap) {
      this.heatDistortionPass.uniforms.uNormalMap.value = this.heatDistortionNormalMap;
    }
    const clamped = THREE.MathUtils.clamp(intensity, 0, 1);
    if (this.heatDistortionPass.uniforms.uIntensity) {
      this.heatDistortionPass.uniforms.uIntensity.value = clamped;
    }
    this.heatDistortionPass.enabled =
      clamped > 0.005 && Boolean(this.heatDistortionPass.uniforms.uNormalMap?.value);
  }

  private ensureTorchPool(): void {
    if (this.torchPool.length >= MAX_ACTIVE_TORCH_LIGHTS) return;
    while (this.torchPool.length < MAX_ACTIVE_TORCH_LIGHTS) {
      // Atténuation physique quadratique (decay = 2) pour un éclairage réaliste sur sol, murs et personnages
      const light = new THREE.PointLight(0xff9f40, 0, 18, 2);
      light.castShadow = false;
      light.visible = false;
      this.torchGroup.add(light);
      this.torchPool.push({ light, assignedIndex: -1 });
    }
  }

  /**
   * Enregistre les sources lumineuses dynamiques réelles de la zone active
   * (lampadaires, foyer de forge, portails, torches de donjon, cristaux, coffres).
   * Les 8 sources les plus proches pilotent de vraies PointLights physiques + le shader 2.5D.
   */
  public setDynamicTorchLights(positions: readonly TorchLightPosition[]): void {
    this.torchSpecs = positions.map((pos, idx) => ({
      x: pos.x,
      y: pos.y,
      z: pos.z,
      seed: idx * 2.17 + pos.x * 0.31 + pos.z * 0.19,
      intensity: pos.intensity ?? this.torchBaseIntensity,
      distance: pos.distance ?? 17,
      outdoor: pos.outdoor ?? false,
      colorHex: pos.color ?? null,
      flickerMode: pos.flickerMode ?? (pos.outdoor ? 'lamp' : 'torch'),
    }));

    if (this.torchSpecs.length === 0) {
      for (let index = 0; index < MAX_ACTIVE_TORCH_LIGHTS; index++) {
        clearSpriteLight(index);
      }
      for (const slot of this.torchPool) {
        slot.light.intensity = 0;
        slot.light.visible = false;
        slot.assignedIndex = -1;
      }
      return;
    }

    this.ensureTorchPool();
    this.updateDynamicTorches(this.effectTime);
  }

  private updateDynamicTorches(time: number): void {
    if (this.torchSpecs.length === 0 || this.torchPool.length === 0) return;

    const focusX = this.camLookAt.x;
    const focusZ = this.camLookAt.z;
    const slotsToRank = Math.min(this.torchPool.length, this.nearestTorchIndices.length);
    this.nearestTorchIndices.fill(-1);
    this.nearestTorchDistanceSq.fill(Number.POSITIVE_INFINITY);

    // Sélectionne les sources les plus proches dans des buffers réutilisés (aucune
    // allocation map/sort/objet par frame, même dans les grands donjons).
    for (let sourceIndex = 0; sourceIndex < this.torchSpecs.length; sourceIndex++) {
      const source = this.torchSpecs[sourceIndex];
      const dx = source.x - focusX;
      const dz = source.z - focusZ;
      const distSq = dx * dx + dz * dz;
      for (let rank = 0; rank < slotsToRank; rank++) {
        if (distSq >= this.nearestTorchDistanceSq[rank]) continue;
        for (let shift = slotsToRank - 1; shift > rank; shift--) {
          this.nearestTorchDistanceSq[shift] = this.nearestTorchDistanceSq[shift - 1];
          this.nearestTorchIndices[shift] = this.nearestTorchIndices[shift - 1];
        }
        this.nearestTorchDistanceSq[rank] = distSq;
        this.nearestTorchIndices[rank] = sourceIndex;
        break;
      }
    }

    let activeCount = 0;
    while (activeCount < slotsToRank && this.nearestTorchIndices[activeCount] >= 0) {
      activeCount++;
    }
    for (let i = 0; i < this.torchPool.length; i++) {
      const slot = this.torchPool[i];
      if (i >= activeCount) {
        slot.light.visible = false;
        slot.light.intensity = 0;
        slot.assignedIndex = -1;
        clearSpriteLight(i);
        continue;
      }

      const sourceIndex = this.nearestTorchIndices[i];
      const distSq = this.nearestTorchDistanceSq[i];
      const spec = this.torchSpecs[sourceIndex];
      slot.assignedIndex = sourceIndex;

      // Atténuation douce autour du rayon de la source, sans couper brutalement
      // les éclairages lorsque la caméra passe de l'un au suivant.
      const dist = Math.sqrt(distSq);
      const rangeFade = 1 - THREE.MathUtils.smoothstep(dist, spec.distance * 1.3, spec.distance * 2);
      if (rangeFade <= 0.01) {
        slot.light.visible = false;
        slot.light.intensity = 0;
        clearSpriteLight(i);
        continue;
      }

      // Modulation organique adaptée au type physique de source lumineuse
      const s = spec.seed;
      const waveA = Math.sin(time * 9.3 + s);
      const waveB = Math.sin(time * 16.7 + s * 1.73) * 0.55;
      const waveC = Math.sin(time * 27.1 + s * 2.41) * 0.25;
      const flickerNorm = (waveA + waveB + waveC) / 1.8; // [-1, 1]

      let intensityFactor = 1;
      let posJitter = 0;
      if (spec.flickerMode === 'torch' || spec.flickerMode === 'forge') {
        intensityFactor = 0.86 + flickerNorm * 0.20;
        posJitter = 0.055;
      } else if (spec.flickerMode === 'lamp') {
        intensityFactor = 0.96 + flickerNorm * 0.05;
        posJitter = 0.015;
      } else if (spec.flickerMode === 'magic') {
        intensityFactor = 0.90 + Math.sin(time * 3.6 + s) * 0.14;
        posJitter = 0.02;
      }

      const sourceBrightness = spec.outdoor
        ? this.outdoorLampBrightness * intensityFactor
        : intensityFactor;
      const resolvedIntensity = spec.intensity * sourceBrightness * rangeFade;

      if (resolvedIntensity <= 0.02) {
        slot.light.visible = false;
        slot.light.intensity = 0;
        clearSpriteLight(i);
        continue;
      }

      slot.light.visible = true;
      slot.light.distance = spec.distance;
      slot.light.intensity = resolvedIntensity;

      // Micro-mouvement de flamme faisant vivre les reflets spéculaires sur les dalles & armures PBR
      slot.light.position.set(
        spec.x + Math.sin(time * 11.4 + s) * posJitter,
        spec.y + Math.cos(time * 13.8 + s * 1.3) * posJitter * 0.7,
        spec.z + Math.cos(time * 10.2 + s * 0.7) * posJitter,
      );

      // Couleur dédiée de la source (cristal émeraude, portail violet, forge braise) ou spectre de torche
      if (spec.colorHex !== null) {
        this.torchColorScratch.setHex(spec.colorHex);
        if (spec.flickerMode === 'forge') {
          this.torchColorScratch.lerp(this.torchHotColor, Math.max(0, flickerNorm) * 0.28);
        }
      } else if (flickerNorm >= 0) {
        this.torchColorScratch.copy(this.torchWarmColor).lerp(this.torchHotColor, flickerNorm * 0.45);
      } else {
        this.torchColorScratch.copy(this.torchWarmColor).lerp(this.torchEmberColor, -flickerNorm * 0.4);
      }
      slot.light.color.copy(this.torchColorScratch);
      setSpriteLight(i, slot.light.position, slot.light.color, slot.light.intensity, slot.light.distance);
    }
  }

  /**
   * Déplace le soleil directionnel et son frustum d'ombre 2048×2048 avec le joueur
   * en alignant sur la grille de texels d'ombre (zéro scintillement des bords d'ombre !).
   */
  private updateShadowFollow(targetX: number, targetZ: number, desiredExtent: number): void {
    const cam = this.dirLight.shadow.camera;
    let extentChanged = false;
    if (Math.abs(this.currentShadowExtent - desiredExtent) > 0.5) {
      this.currentShadowExtent = desiredExtent;
      cam.left = -desiredExtent;
      cam.right = desiredExtent;
      cam.top = desiredExtent;
      cam.bottom = -desiredExtent;
      cam.updateProjectionMatrix();
      extentChanged = true;
    }

    // Alignement sur la grille des texels d'ombre pour des ombres 100 % stables en mouvement
    const worldUnitsPerTexel = (this.currentShadowExtent * 2) / SHADOW_MAP_SIZE;
    const snappedX = Math.round(targetX / worldUnitsPerTexel) * worldUnitsPerTexel;
    const snappedZ = Math.round(targetZ / worldUnitsPerTexel) * worldUnitsPerTexel;
    const ox = this.dirLightOffset.x;
    const oy = this.dirLightOffset.y;
    const oz = this.dirLightOffset.z;

    if (
      !extentChanged &&
      snappedX === this.lastShadowSnapX &&
      snappedZ === this.lastShadowSnapZ &&
      Math.abs(ox - this.lastShadowOffX) < 1e-4 &&
      Math.abs(oy - this.lastShadowOffY) < 1e-4 &&
      Math.abs(oz - this.lastShadowOffZ) < 1e-4
    ) {
      return;
    }

    this.lastShadowSnapX = snappedX;
    this.lastShadowSnapZ = snappedZ;
    this.lastShadowOffX = ox;
    this.lastShadowOffY = oy;
    this.lastShadowOffZ = oz;

    this.dirLight.target.position.set(snappedX, 0, snappedZ);
    this.dirLight.position.set(snappedX + ox, oy, snappedZ + oz);
    this.dirLight.target.updateMatrixWorld();
  }

  /**
   * Adapte ambiance lumineuse, couleur de fond, brume et tonalité des torches selon la zone active.
   */
  public setZoneLighting(zoneId: ZoneId): void {
    if (this.activeLightingZone === zoneId) return;
    this.activeLightingZone = zoneId;
    this.renderer.toneMappingExposure = 1.05;

    if (zoneId === 'overworld') {
      this.overworldBgColor.setHex(0x1b5e85);
      this.overworldFog.color.setHex(0x216b94);
      this.overworldFog.near = 115;
      this.overworldFog.far = 265;
      this.scene.background = this.overworldBgColor;
      this.scene.fog = this.overworldFog;

      // Lumière dorée diorama calibrée : ombres nettes (~39% contraste) sans faire bloomer la neige
      this.ambientLight.color.setHex(0xfff4e0);
      this.ambientLight.intensity = 0.28;

      this.hemiLight.color.setHex(0xb4e2ff);
      this.hemiLight.groundColor.setHex(0x637a3f);
      this.hemiLight.intensity = 0.32;

      this.dirLight.color.setHex(0xffe5ba);
      this.dirLight.intensity = 1.55;
      this.dirLightOffset.set(26, 42, 22);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      // Pas de torches de donjon sur l'overworld
      this.setDynamicTorchLights([]);
      if (this.ssaoPass) {
        this.ssaoPass.setAoStrength(0.42);
      }
      this.updateShadowFollow(this.camLookAt.x, this.camLookAt.z, this.currentShadowExtent);
      return;
    }

    const dungeon = DUNGEONS[zoneId];
    const pal = DUNGEON_PALETTE[dungeon.theme];
    this.scene.background = new THREE.Color(pal.bgHex);

    if (dungeon.theme === 'ghost_cave') {
      this.scene.fog = new THREE.Fog(pal.bgHex, 48, 125);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.36;

      this.hemiLight.color.setHex(0x8899e6);
      this.hemiLight.groundColor.setHex(0x211836);
      this.hemiLight.intensity = 0.28;

      this.dirLight.color.setHex(0xd6c4ff);
      this.dirLight.intensity = 0.96;
      this.dirLightOffset.set(14, 34, 18);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0xffa64a);
      this.torchHotColor.setHex(0xffd578);
      this.torchEmberColor.setHex(0xff7729);
      this.torchBaseIntensity = 10.0;
    } else if (dungeon.theme === 'corsair_cove') {
      this.scene.fog = new THREE.Fog(pal.bgHex, 50, 130);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.42;

      this.hemiLight.color.setHex(0x6fd8e8);
      this.hemiLight.groundColor.setHex(0x1f3644);
      this.hemiLight.intensity = 0.34;

      this.dirLight.color.setHex(0xc8f4ff);
      this.dirLight.intensity = 1.04;
      this.dirLightOffset.set(15, 34, 18);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0xffb84d);
      this.torchHotColor.setHex(0xffe184);
      this.torchEmberColor.setHex(0xff7f2e);
      this.torchBaseIntensity = 10.5;
    } else if (dungeon.theme === 'sunken_sanctum') {
      this.scene.fog = new THREE.Fog(pal.bgHex, 46, 120);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.38;

      this.hemiLight.color.setHex(0x7be0b4);
      this.hemiLight.groundColor.setHex(0x1a2e28);
      this.hemiLight.intensity = 0.30;

      this.dirLight.color.setHex(0xb8ffdf);
      this.dirLight.intensity = 0.96;
      this.dirLightOffset.set(14, 34, 18);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0x5ef2a8);
      this.torchHotColor.setHex(0xa8ffd4);
      this.torchEmberColor.setHex(0x28b878);
      this.torchBaseIntensity = 10.2;
    } else if (dungeon.theme === 'sphinx_tomb') {
      this.scene.fog = new THREE.Fog(pal.bgHex, 52, 135);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.44;

      this.hemiLight.color.setHex(0xffd78a);
      this.hemiLight.groundColor.setHex(0x4a331c);
      this.hemiLight.intensity = 0.34;

      this.dirLight.color.setHex(0xffe6ad);
      this.dirLight.intensity = 1.12;
      this.dirLightOffset.set(16, 36, 20);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0xffb63d);
      this.torchHotColor.setHex(0xffe68a);
      this.torchEmberColor.setHex(0xe87c1c);
      this.torchBaseIntensity = 11.2;
    } else if (dungeon.theme === 'frost_forge') {
      this.scene.fog = new THREE.Fog(pal.bgHex, 48, 128);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.40;

      this.hemiLight.color.setHex(0xa8e0ff);
      this.hemiLight.groundColor.setHex(0x1b2b3d);
      this.hemiLight.intensity = 0.32;

      this.dirLight.color.setHex(0xd6f0ff);
      this.dirLight.intensity = 1.05;
      this.dirLightOffset.set(14, 35, 19);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0x64d8ff);
      this.torchHotColor.setHex(0xffb454);
      this.torchEmberColor.setHex(0x3a9ee8);
      this.torchBaseIntensity = 10.8;
    } else {
      this.scene.fog = new THREE.Fog(pal.bgHex, 52, 135);
      this.ambientLight.color.setHex(dungeon.ambientLightColor);
      this.ambientLight.intensity = 0.34;

      this.hemiLight.color.setHex(0xff9f70);
      this.hemiLight.groundColor.setHex(0x2e151d);
      this.hemiLight.intensity = 0.26;

      this.dirLight.color.setHex(0xffcfa3);
      this.dirLight.intensity = 0.92;
      this.dirLightOffset.set(16, 36, 20);
      this.sunDirection.copy(this.dirLightOffset).normalize();

      this.torchWarmColor.setHex(0xff8633);
      this.torchHotColor.setHex(0xffbe55);
      this.torchEmberColor.setHex(0xe8481c);
      this.torchBaseIntensity = 11.5;
    }

    if (this.scene.environment) {
      this.scene.environmentIntensity = 0.26;
    }
    if (this.ssaoPass) {
      this.ssaoPass.setAoStrength(0.55);
    }
    this.updateShadowFollow(this.camLookAt.x, this.camLookAt.z, SHADOW_EXTENT_GAMEPLAY);
  }

  /**
   * Ajoute une impulsion de tremblement d'écran (screen shake).
   */
  public addShake(amount: number): void {
    this.internalShake = Math.min(1.0, Math.max(this.internalShake, amount));
  }

  /**
   * Téléporte instantanément la caméra sur une position (utile lors d'un changement de zone).
   */
  public snapCameraTo(x: number, z: number, zoom = 1.0): void {
    this.currentZoom = zoom;
    this.maritimeLeadX = 0;
    this.maritimeLeadZ = 0;
    this.camPos.set(
      x,
      BASE_CAM_OFFSET_Y * zoom,
      z + BASE_CAM_OFFSET_Z * zoom,
    );
    this.camLookAt.set(x, LOOK_OFFSET_Y, z + LOOK_OFFSET_Z);
    this.camera.position.copy(this.camPos);
    this.camera.lookAt(this.camLookAt);
    this.cameraInitialized = true;
    this.updateShadowFollow(x, z, SHADOW_EXTENT_GAMEPLAY * Math.max(1, zoom));
  }

  private getTargetZoom(state: GameState): number {
    if (state.cinematic) {
      return state.cinematic.targetZoom;
    }
    if (state.portalTransition) {
      const pt = state.portalTransition;
      if (pt.phase === 'entering') {
        const zoomT = THREE.MathUtils.clamp((pt.elapsed - 0.3) / 0.85, 0, 1);
        return 1.0 - 0.22 * zoomT;
      }
      const exitT = THREE.MathUtils.clamp(pt.elapsed / Math.max(0.05, pt.duration), 0, 1);
      return 0.86 + 0.14 * exitT;
    }
    if (state.zoneId === 'overworld') {
      const mode = state.ship.mode;
      if (mode === 'sailing') {
        const speedRatio = THREE.MathUtils.clamp(Math.abs(state.ship.speed) / 13.5, 0, 1);
        return 1.22 + 0.14 * speedRatio;
      }
      if (mode === 'boarding' || mode === 'docking') {
        return 1.14;
      }
      if (mode === 'disembarking') {
        return 1.04;
      }
    }
    if (state.dialogue.active || state.inVillage) {
      return 0.85;
    }
    if (
      state.zoneId === 'dungeon_dragon_lair' &&
      (state.activeBossId !== null || state.player.z < 7)
    ) {
      return 1.15;
    }
    return 1.0;
  }

  /**
   * Anime le post-processing (Tilt-Shift) et le scintillement dynamique des torches de donjon.
   */
  public update(dt: number): void {
    const safeDt = Math.min(Math.max(dt, 0), 0.05);
    this.effectTime += safeDt;

    if (this.tiltShiftPass && this.tiltShiftPass.uniforms.uTime) {
      this.tiltShiftPass.uniforms.uTime.value = this.effectTime;
    }
    if (
      this.heatDistortionPass &&
      this.heatDistortionPass.enabled &&
      this.heatDistortionPass.uniforms.uTime
    ) {
      this.heatDistortionPass.uniforms.uTime.value = this.effectTime;
    }

    this.updateDynamicTorches(this.effectTime);
    this.updatedSinceLastRender = true;
  }

  /**
   * Met à jour la caméra 2.5D : orbite douce sur l'Écran Titre, suivi amorti en jeu,
   * zoom contextuel (village/dialogue 0.85, boss 1.15), suivi de la shadow camera
   * et screen shake actif même pendant le hitstop.
   */
  public updateCamera(state: GameState, dt: number): void {
    const safeDt = Math.min(Math.max(dt, 0.0001), 0.05);
    this.lastCameraDt = safeDt;
    this.setZoneLighting(state.zoneId);

    // Orbite panoramique douce au-dessus de l'île pour l'Écran Titre
    if (state.screen === 'title') {
      this.titleOrbitAngle += safeDt * 0.14;
      const orbitRadius = 35;
      const centerX = 0;
      const centerZ = 6;
      const targetX = centerX + Math.sin(this.titleOrbitAngle) * orbitRadius;
      const targetZ = centerZ + Math.cos(this.titleOrbitAngle) * orbitRadius;
      const targetY = 25 + Math.sin(this.titleOrbitAngle * 1.5) * 1.8;

      if (!this.cameraInitialized || this.lastScreen !== 'title') {
        this.camPos.set(targetX, targetY, targetZ);
        this.camLookAt.set(centerX, 0.5, centerZ);
        this.cameraInitialized = true;
      } else {
        const alpha = 1 - Math.exp(-3.5 * safeDt);
        this.tempVec.set(targetX, targetY, targetZ);
        this.camPos.lerp(this.tempVec, alpha);
        this.tempVec.set(centerX, 0.5, centerZ);
        this.camLookAt.lerp(this.tempVec, alpha);
      }

      this.camera.position.copy(this.camPos);
      this.camera.lookAt(this.camLookAt);
      this.updateShadowFollow(centerX, centerZ, SHADOW_EXTENT_TITLE);
      this.lastScreen = state.screen;
      return;
    }

    const isMaritime =
      state.zoneId === 'overworld' && state.ship.mode !== 'parked';
    const targetZoom = this.getTargetZoom(state);
    const zoomRate = isMaritime ? 3.2 : 5.0;
    const zoomAlpha = 1 - Math.exp(-zoomRate * safeDt);
    this.currentZoom += (targetZoom - this.currentZoom) * zoomAlpha;

    // Cible horizontale lissée : cinématique de boss, anticipation maritime ou joueur
    let focusX = state.player.x;
    let focusZ = state.player.z;
    let desiredLeadX = 0;
    let desiredLeadZ = 0;

    if (state.cinematic) {
      focusX = state.cinematic.focusX;
      focusZ = state.cinematic.focusZ;
    } else if (state.portalTransition) {
      const pt = state.portalTransition;
      if (pt.phase === 'entering') {
        const focusT = THREE.MathUtils.clamp((pt.elapsed - 0.15) / 0.9, 0, 1);
        focusX = state.player.x + (pt.portalX - state.player.x) * focusT;
        focusZ = state.player.z + (pt.portalZ - state.player.z) * focusT;
      } else {
        focusX = state.player.x;
        focusZ = state.player.z;
      }
    } else if (state.zoneId === 'overworld') {
      if (state.ship.mode === 'sailing') {
        focusX = state.ship.position.x;
        focusZ = state.ship.position.z;
        desiredLeadX = THREE.MathUtils.clamp(state.ship.vx * 0.24, -3.6, 3.6);
        desiredLeadZ = THREE.MathUtils.clamp(state.ship.vz * 0.2, -3.0, 3.0);
      } else if (state.ship.mode === 'docking') {
        const land = state.ship.transition?.landingPos;
        if (land) {
          focusX = state.ship.position.x * 0.72 + land.x * 0.28;
          focusZ = state.ship.position.z * 0.72 + land.z * 0.28;
        } else {
          focusX = state.ship.position.x;
          focusZ = state.ship.position.z;
        }
      } else if (
        state.ship.mode === 'boarding' ||
        state.ship.mode === 'disembarking'
      ) {
        focusX = state.player.x * 0.65 + state.ship.position.x * 0.35;
        focusZ = state.player.z * 0.65 + state.ship.position.z * 0.35;
      }
    }

    const leadAlpha = 1 - Math.exp(-3.0 * safeDt);
    this.maritimeLeadX += (desiredLeadX - this.maritimeLeadX) * leadAlpha;
    this.maritimeLeadZ += (desiredLeadZ - this.maritimeLeadZ) * leadAlpha;

    const targetX = focusX + this.maritimeLeadX;
    const targetZ = focusZ + this.maritimeLeadZ;

    const desiredPosX = targetX;
    const desiredPosY = BASE_CAM_OFFSET_Y * this.currentZoom;
    const desiredPosZ = targetZ + BASE_CAM_OFFSET_Z * this.currentZoom;
    const desiredLookX = targetX;
    const desiredLookY = LOOK_OFFSET_Y;
    const desiredLookZ = targetZ + LOOK_OFFSET_Z;

    const distSq =
      (desiredLookX - this.camLookAt.x) ** 2 +
      (desiredLookZ - this.camLookAt.z) ** 2;

    // Snap si on sort de l'écran titre ou lors d'une téléportation / transition de zone
    if (!this.cameraInitialized || this.lastScreen === 'title' || distSq > 400) {
      this.snapCameraTo(targetX, targetZ, targetZoom);
    } else {
      const followRate = isMaritime ? 5.8 : 8.0;
      const followAlpha = 1 - Math.exp(-followRate * safeDt);
      this.camPos.x += (desiredPosX - this.camPos.x) * followAlpha;
      this.camPos.y += (desiredPosY - this.camPos.y) * followAlpha;
      this.camPos.z += (desiredPosZ - this.camPos.z) * followAlpha;

      this.camLookAt.x += (desiredLookX - this.camLookAt.x) * followAlpha;
      this.camLookAt.y += (desiredLookY - this.camLookAt.y) * followAlpha;
      this.camLookAt.z += (desiredLookZ - this.camLookAt.z) * followAlpha;
    }

    this.lastScreen = state.screen;

    // Décroissance & application du screen shake (modulé par l'option Screen-Shake 0 % - 100 %)
    this.internalShake = Math.max(0, this.internalShake - safeDt * 2.8);
    const shakeOptionMult = Math.max(0, Math.min(1, state.options?.screenShakeIntensity ?? 1));
    const shakeStrength = Math.max(this.internalShake, state.screenShake) * shakeOptionMult;
    this.shakeClock += safeDt * 58;

    let shakeX = 0;
    let shakeY = 0;
    if (shakeStrength > 0.002) {
      const amp = shakeStrength * 0.72;
      shakeX = Math.sin(this.shakeClock * 1.3) * amp;
      shakeY = Math.cos(this.shakeClock * 1.9) * amp * 0.75;
    }

    this.camera.position.set(
      this.camPos.x + shakeX,
      this.camPos.y + shakeY,
      this.camPos.z,
    );
    this.camera.lookAt(
      this.camLookAt.x + shakeX * 0.45,
      this.camLookAt.y + shakeY * 0.45,
      this.camLookAt.z,
    );

    // Suivi du soleil directionnel 2048×2048 autour du focus pour des ombres ultra-nettes
    const shadowExtent = SHADOW_EXTENT_GAMEPLAY * Math.max(0.95, this.currentZoom);
    this.updateShadowFollow(this.camLookAt.x, this.camLookAt.z, shadowExtent);
  }

  /**
   * Convertit des coordonnées normalisées NDC ([-1, 1]) vers le plan logique `y = 0`.
   */
  public ndcToWorld(ndcX: number, ndcY: number): Vec2 | null {
    this.pointerNdc.set(ndcX, ndcY);
    this.raycaster.setFromCamera(this.pointerNdc, this.camera);
    const hit = this.raycaster.ray.intersectPlane(this.groundPlane, this.rayHit);
    if (!hit) return null;

    return { x: hit.x, z: hit.z };
  }

  /**
   * Convertit des coordonnées souris écran (clientX, clientY) vers le plan logique `y = 0`.
   */
  public screenToWorld(clientX: number, clientY: number): Vec2 | null {
    const rect = this.domElement.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return null;

    const ndcX = ((clientX - rect.left) / rect.width) * 2 - 1;
    const ndcY = -((clientY - rect.top) / rect.height) * 2 + 1;
    return this.ndcToWorld(ndcX, ndcY);
  }

  /**
   * Projette un point 3D du monde vers `out` sans allocation ni reflow DOM.
   */
  public worldToScreenInto(
    x: number,
    y: number,
    z: number,
    out: ProjectedPoint,
  ): ProjectedPoint {
    this.projVec.set(x, y, z);
    this.projVec.project(this.camera);

    out.x = (this.projVec.x * 0.5 + 0.5) * this.viewportWidth;
    out.y = (-this.projVec.y * 0.5 + 0.5) * this.viewportHeight;
    out.visible = this.projVec.z >= -1 && this.projVec.z <= 1;
    return out;
  }

  /**
   * Projette un point 3D du monde vers des coordonnées 2D en pixels dans le conteneur.
   */
  public worldToScreen(x: number, y: number, z: number): ProjectedPoint {
    return this.worldToScreenInto(x, y, z, { x: 0, y: 0, visible: false });
  }

  /**
   * Ajoute une ou plusieurs textures dans la file de pré-upload GPU progressif (`renderer.initTexture`).
   * Évite les gels `gl.texImage2D` lors de la première apparition d'un ennemi, boss, sort ou île.
   */
  public enqueueTextureWarmup(
    textures: THREE.Texture | readonly THREE.Texture[],
    highPriority = false,
  ): number {
    const list = Array.isArray(textures) ? textures : [textures];
    let added = 0;
    for (let i = 0; i < list.length; i++) {
      const tex = list[i];
      if (!tex || this.warmedTextures.has(tex) || this.queuedTextures.has(tex)) {
        continue;
      }
      this.queuedTextures.add(tex);
      if (highPriority) {
        this.textureWarmupQueue.unshift(tex);
      } else {
        this.textureWarmupQueue.push(tex);
      }
      added += 1;
    }
    return added;
  }

  /**
   * Pré-uploade un petit lot de textures vers le GPU dans un budget CPU strict par frame.
   */
  public stepTextureWarmup(budgetMs = 2.2, maxPerFrame = 4): number {
    if (this.textureWarmupQueue.length === 0) return 0;
    const initTex = this.renderer.initTexture;
    if (typeof initTex !== 'function') {
      this.textureWarmupQueue.length = 0;
      return 0;
    }

    const limit = this.isSoftwareRenderer ? Math.min(2, maxPerFrame) : maxPerFrame;
    const start = typeof performance !== 'undefined' ? performance.now() : 0;
    let uploaded = 0;

    while (this.textureWarmupQueue.length > 0 && uploaded < limit) {
      const tex = this.textureWarmupQueue.shift()!;
      this.queuedTextures.delete(tex);
      if (this.warmedTextures.has(tex)) continue;

      const img = tex.image as { width?: number; height?: number; complete?: boolean } | null | undefined;
      // Ignore les images HTML non encore décodées (elles seront pré-uploadées quand prêtes)
      if (!img) continue;
      if ('complete' in img && img.complete === false) continue;

      try {
        initTex.call(this.renderer, tex);
        this.warmedTextures.add(tex);
        this.warmedTextureCount += 1;
        uploaded += 1;
      } catch {
        this.warmedTextures.add(tex);
      }

      if (
        start > 0 &&
        typeof performance !== 'undefined' &&
        performance.now() - start >= budgetMs
      ) {
        break;
      }
    }
    return uploaded;
  }

  public getTextureWarmupStats(): { queued: number; warmed: number } {
    return {
      queued: this.textureWarmupQueue.length,
      warmed: this.warmedTextureCount,
    };
  }

  /**
   * Rend la scène via le pipeline Post-Processing (EffectComposer) ou en fallback direct.
   * Rétrocompatible : `render()` sans argument ou `render(dt)` avec delta-time.
   */
  public render(dt?: number): void {
    const stepDt = dt !== undefined ? dt : this.lastCameraDt;
    if (dt !== undefined || !this.updatedSinceLastRender) {
      this.update(stepDt);
    }
    this.updatedSinceLastRender = false;

    // Pré-upload progressif GPU de 2 à 4 textures en attente (budget <= 2.2 ms/frame)
    this.stepTextureWarmup(2.2, 4);

    if (this.postProcessingActive && this.composer) {
      this.composer.render(stepDt);
    } else {
      this.renderer.render(this.scene, this.camera);
    }
  }

  public resize(): void {
    const width = Math.max(1, this.container.clientWidth || window.innerWidth);
    const height = Math.max(1, this.container.clientHeight || window.innerHeight);
    this.viewportWidth = width;
    this.viewportHeight = height;
    const pixelRatio = this.isSoftwareRenderer
      ? this.getPixelRatio()
      : Math.min(this.activePixelRatio || this.getPixelRatio(), MAX_HARDWARE_PIXEL_RATIO);

    const aspect = width / height;
    this.camera.aspect = aspect;
    this.camera.fov = computeResponsiveFov(aspect);
    this.camera.updateProjectionMatrix();

    this.renderer.setPixelRatio(pixelRatio);
    this.renderer.setSize(width, height);

    if (this.composer) {
      this.composer.setPixelRatio(pixelRatio);
      this.composer.setSize(width, height);
    }

    const effW = Math.max(1, Math.floor(width * pixelRatio));
    const effH = Math.max(1, Math.floor(height * pixelRatio));

    if (this.tiltShiftPass) {
      updateTiltShiftResolution(this.tiltShiftPass, effW, effH);
    }
    if (this.ssaoPass) {
      this.ssaoPass.setSize(effW, effH);
    }
  }

  public dispose(): void {
    window.removeEventListener('resize', this.boundResize);

    for (const slot of this.torchPool) {
      this.torchGroup.remove(slot.light);
    }
    this.torchPool.length = 0;
    this.torchSpecs.length = 0;
    this.scene.remove(this.torchGroup);

    this.disposePostProcessing();
    this.heatDistortionNormalMap = null;
    if (this.envRenderTarget) {
      this.scene.environment = null;
      this.envRenderTarget.dispose();
      this.envRenderTarget = null;
    }
    this.renderer.dispose();

    if (this.domElement.parentNode === this.container) {
      this.container.removeChild(this.domElement);
    }
  }
}
