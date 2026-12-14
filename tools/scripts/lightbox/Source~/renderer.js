// Rebuild offline viewer bundle from Source~ with npm ci && npm run build.
import { NeutralToneMapping, Scene, Box3, Vector3, OrthographicCamera, WebGLRenderer, PMREMGenerator, DirectionalLight } from "three";
import { GLTFLoader } from "three/addons/loaders/GLTFLoader.js";
import { RoomEnvironment } from "three/addons/environments/RoomEnvironment.js";

// Share one WebGL context across the grid, detail and history. Each canvas keeps its last frame.
let renderer, environment;
function setup() {
  const gl = new WebGLRenderer({ antialias: true, alpha: true });
  gl.toneMapping = NeutralToneMapping;
  const generator = new PMREMGenerator(gl);
  const room = new RoomEnvironment();
  environment = generator.fromScene(room, 0.04).texture;
  room.dispose();
  generator.dispose();
  renderer = gl;
}

function dispose(scene) {
  const resources = new Set();
  scene.traverse((node) => {
    if (node.geometry) resources.add(node.geometry);
    if (node.skeleton) resources.add(node.skeleton);
    if (!node.material) return;
    for (const mat of [node.material].flat()) {
      resources.add(mat);
      for (const value of Object.values(mat)) if (value?.isTexture) resources.add(value);
    }
  });
  for (const resource of resources) {
    if (resource.isTexture) resource.image?.close?.();
    resource.dispose();
  }
}

export async function load(src) {
  if (!renderer) setup();
  const { scene: model } = await new GLTFLoader().loadAsync(src);
  const bounds = new Box3().setFromObject(model, true);
  const diameter = bounds.getSize(new Vector3()).length();
  if (!diameter || !Number.isFinite(diameter)) {
    dispose(model);
    throw new Error("Нет видимой геометрии");
  }
  const scene = new Scene();
  scene.add(model);
  model.scale.setScalar(1 / diameter);
  model.position.copy(bounds.getCenter(new Vector3())).multiplyScalar(-1 / diameter);
  scene.environment = environment;
  scene.environmentIntensity = 0.16;
  const camera = new OrthographicCamera(-1, 1, 1, -1, 0.1, 5);
  const light = new DirectionalLight(0xfff5ec, 1.8);
  scene.add(light);

  return {
    dispose: () => dispose(scene),
    draw(canvas, { yaw, pitch, k, cx, cy }, width, height) {
      const span = Math.min(width, height) * k;
      camera.left = cx - 0.5 - width / (2 * span);
      camera.right = camera.left + width / span;
      camera.top = 0.5 - cy + height / (2 * span);
      camera.bottom = camera.top - height / span;
      camera.updateProjectionMatrix();
      camera.position.setFromSphericalCoords(2, Math.PI / 2 - pitch, yaw);
      camera.lookAt(0, 0, 0);
      light.position.set(-2, 4, 3).applyQuaternion(camera.quaternion);
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
      }
      if (renderer.domElement.width !== width || renderer.domElement.height !== height)
        renderer.setSize(width, height, false);
      renderer.render(scene, camera);
      const ctx = canvas.getContext("2d");
      ctx.globalCompositeOperation = "copy";
      ctx.drawImage(renderer.domElement, 0, 0);
    },
  };
}
