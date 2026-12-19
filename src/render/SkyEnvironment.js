import * as THREE from 'three';
import { Sky } from 'three/addons/objects/Sky.js';

/**
 * SOTA 环境反射：用 Preetham 大气散射天空生成 PMREM 环境贴图。
 * 替代 RoomEnvironment（室内白光 IBL），让车漆/玻璃/水面反射的是与场景一致的真实天光，
 * 从根源消除俯视车顶"整片天光烧成白板"的问题。
 *
 * 参考：three.js 官方 webgl_materials_car.html + objects/Sky.js
 */
export function createSkyEnvironment(renderer, opts = {}) {
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();

  const scene = new THREE.Scene();
  const sky = new Sky();
  sky.scale.setScalar(10000);
  scene.add(sky);

  const u = sky.material.uniforms;
  // 默认晴天：低浑浊度、干净天光
  u.turbidity.value = opts.turbidity ?? 3.5;
  u.rayleigh.value = opts.rayleigh ?? 1.6;
  u.mieCoefficient.value = opts.mieCoefficient ?? 0.006;
  u.mieDirectionalG.value = opts.mieDirectionalG ?? 0.8;

  const sunElevation = opts.sunElevation ?? 34;   // 度
  const sunAzimuth = opts.sunAzimuth ?? 150;      // 度
  const phi = THREE.MathUtils.degToRad(90 - sunElevation);
  const theta = THREE.MathUtils.degToRad(sunAzimuth);
  const sunPos = new THREE.Vector3(
    Math.cos(phi) * Math.cos(theta),
    Math.sin(phi),
    Math.cos(phi) * Math.sin(theta)
  );
  u.sunPosition.value.copy(sunPos);

  // 从天空场景生成环境贴图（PMREM 会做正确的卷积与 mip）
  const renderTarget = pmrem.fromScene(sky, 0.04, 0.1, 1000);
  const texture = renderTarget.texture;
  pmrem.dispose();

  return {
    texture,
    sunPosition: sunPos.clone(),
    dispose() { renderTarget.dispose(); texture.dispose(); },
  };
}
