// Thin ThreeJS layer. All meshing and the choice of what to draw is done in C#; this file only renders.
// Math coordinates are used directly: z is up (camera.up = +z).
import * as THREE from "three";
import { OrbitControls } from "three/addons/controls/OrbitControls.js";

let host, renderer, scene, camera, controls, resizeObserver;
let mesh = null;          // the drawn triangles (non-indexed: 3 vertices per triangle, flat colours)
let wire = null;          // edges of the triangles, child of `mesh`
let wireVisible = true;
let boxLines = null;      // the input box
let fitted = false;

const material = new THREE.MeshLambertMaterial({ vertexColors: true, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 });
const wireMaterial = new THREE.LineBasicMaterial({ color: 0x000000, transparent: true, opacity: 0.35 });

export function init(hostElement) {
    host = hostElement;

    renderer = new THREE.WebGLRenderer({ antialias: true });
    host.appendChild(renderer.domElement);

    scene = new THREE.Scene();
    scene.background = new THREE.Color(0x0f141a);

    camera = new THREE.PerspectiveCamera(40, 1, 0.01, 1000);
    camera.up.set(0, 0, 1);
    camera.position.set(3, -4, 2.5);

    controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;

    scene.add(new THREE.AmbientLight(0xffffff, 0.75));
    // lights follow the camera, so the side you look at is always lit
    const head = new THREE.DirectionalLight(0xffffff, 1.9);
    head.position.set(0.3, 0.6, 1);
    camera.add(head);
    const rim = new THREE.DirectionalLight(0x9fb8ff, 0.5);
    rim.position.set(-1, -0.4, -0.6);
    camera.add(rim);
    scene.add(camera);

    resizeObserver = new ResizeObserver(resize);
    resizeObserver.observe(host);
    window.addEventListener("resize", resize);

    resize();
    renderer.setAnimationLoop(render);
}

function render() {
    controls.update();
    renderer.render(scene, camera);
}

function resize() {
    if (!renderer) return;
    const rect = host.getBoundingClientRect();
    const w = Math.max(Math.floor(rect.width), 1);
    const h = Math.max(Math.floor(rect.height), 1);
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
    render();
}

// Uint8Array (from a .NET byte[]) -> Float32Array view without copying when alignment allows.
function asFloat32(bytes) {
    return bytes.byteOffset % 4 === 0
        ? new Float32Array(bytes.buffer, bytes.byteOffset, bytes.byteLength / 4)
        : new Float32Array(bytes.slice().buffer);
}

/**
 * New box: [x0, x1, y0, y1, z0, z1]. Draws its outline and, the first time or when asked, aims the camera at it.
 */
export function setBox(box, refit) {
    if (boxLines) {
        scene.remove(boxLines);
        boxLines.geometry.dispose();
    }
    const [x0, x1, y0, y1, z0, z1] = box;
    const geometry = new THREE.EdgesGeometry(new THREE.BoxGeometry(x1 - x0, y1 - y0, z1 - z0));
    boxLines = new THREE.LineSegments(geometry, new THREE.LineBasicMaterial({ color: 0x55657a }));
    boxLines.position.set((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
    scene.add(boxLines);

    if (refit || !fitted) {
        fitted = true;
        const center = new THREE.Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
        const radius = 0.5 * Math.hypot(x1 - x0, y1 - y0, z1 - z0);
        const distance = radius / Math.sin(THREE.MathUtils.degToRad(camera.fov / 2)) * 1.05;
        const direction = new THREE.Vector3(0.55, -0.75, 0.45).normalize();
        controls.target.copy(center);
        camera.position.copy(center).addScaledVector(direction, distance);
        camera.near = distance / 100;
        camera.far = distance * 10;
        camera.updateProjectionMatrix();
        controls.update();
    }
}

/**
 * Triangles to draw: positions (9 floats per triangle) and colours (9 floats per triangle, linear RGB),
 * both as raw bytes of float32 arrays.
 */
export function setTriangles(positionBytes, colorBytes) {
    clearMesh();
    const positions = asFloat32(positionBytes);
    if (positions.length === 0) return;

    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.BufferAttribute(new Float32Array(positions), 3));
    geometry.setAttribute("color", new THREE.BufferAttribute(new Float32Array(asFloat32(colorBytes)), 3));
    geometry.computeVertexNormals();      // non-indexed: flat normal per triangle

    mesh = new THREE.Mesh(geometry, material);
    wire = new THREE.LineSegments(new THREE.WireframeGeometry(geometry), wireMaterial);
    wire.visible = wireVisible;
    mesh.add(wire);
    scene.add(mesh);
}

function clearMesh() {
    if (!mesh) return;
    scene.remove(mesh);
    mesh.geometry.dispose();
    if (wire) wire.geometry.dispose();
    mesh = null;
    wire = null;
}

export function setWireframe(visible) {
    wireVisible = visible;
    if (wire) wire.visible = visible;
}

export function dispose() {
    if (!renderer) return;
    renderer.setAnimationLoop(null);
    resizeObserver?.disconnect();
    window.removeEventListener("resize", resize);
    clearMesh();
    controls.dispose();
    renderer.dispose();
    renderer.domElement.remove();
    renderer = null;
}
