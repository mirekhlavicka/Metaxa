// Thin ThreeJS layer. All meshing and the choice of what to draw is done in C#; this file only renders.
// Math coordinates are used directly: z is up (camera.up = +z).
import * as THREE from "three";
import { TrackballControls } from "three/addons/controls/TrackballControls.js";

let host, renderer, scene, camera, controls, resizeObserver;
let mesh = null;          // the drawn triangles (non-indexed: 3 vertices per triangle, flat colours)
let wire = null;          // edges of the triangles, child of `mesh`
let wireVisible = true;
let boxLines = null;      // the input box
let lastBox = null;       // [x0, x1, y0, y1, z0, z1] of the current box, for resetView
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

    // Trackball: free rotation about any axis, the right choice for a 3D object (an orbit / turntable keeps z up,
    // which suits a chart of a function). Left drag or one finger rotates, right drag or two fingers pan,
    // wheel or pinch zooms.
    controls = new TrackballControls(camera, renderer.domElement);
    controls.rotateSpeed = 3.0;
    controls.zoomSpeed = 1.2;
    controls.panSpeed = 0.8;
    controls.dynamicDampingFactor = 0.15;
    controls.keys = ["", "", ""];        // no A / S / D modifier keys: they would react to typing in the inputs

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
    controls.handleResize();             // the trackball maps the pointer to the canvas rectangle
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

    lastBox = box;
    if (refit || !fitted) {
        fitted = true;
        fit(box);
    }
}

/** Aims the camera at the box again from the default direction, z up. */
export function resetView() {
    if (lastBox) fit(lastBox);
}

function fit([x0, x1, y0, y1, z0, z1]) {
    const center = new THREE.Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
    const radius = 0.5 * Math.hypot(x1 - x0, y1 - y0, z1 - z0);
    // fit the box into the narrower direction too (portrait phones)
    const halfFov = THREE.MathUtils.degToRad(camera.fov / 2);
    const half = Math.min(halfFov, Math.atan(Math.tan(halfFov) * camera.aspect));
    const distance = radius / Math.sin(half) * 1.05;
    const direction = new THREE.Vector3(0.55, -0.75, 0.45).normalize();

    stopMotion();
    controls.target.copy(center);
    camera.up.set(0, 0, 1);
    camera.position.copy(center).addScaledVector(direction, distance);
    camera.lookAt(center);
    camera.near = distance / 100;
    camera.far = distance * 10;
    camera.updateProjectionMatrix();
    controls.update();
}

/** Ends any remaining spin, zoom or pan of the trackball (its damping would continue it). */
function stopMotion() {
    controls._movePrev?.copy(controls._moveCurr);
    controls._zoomStart?.copy(controls._zoomEnd);
    controls._panStart?.copy(controls._panEnd);
    controls._touchZoomDistanceStart = controls._touchZoomDistanceEnd;
}

/** True on narrow screens (phones), where the panel starts closed. */
export function isNarrow() {
    return window.matchMedia("(max-width: 760px)").matches;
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

// ---- query string (deep links like ?example=Torus, for sharing) ----

/** Value of the query string parameter, or null when it is not present. */
export function getQueryParam(name) {
    return new URLSearchParams(window.location.search).get(name);
}

/**
 * Sets a query string parameter without reloading the page and without adding a history entry.
 * An empty or null value removes the parameter.
 */
export function setQueryParam(name, value) {
    const params = new URLSearchParams(window.location.search);
    if (value === null || value === undefined || value === "") params.delete(name);
    else params.set(name, value);
    // URLSearchParams writes spaces as "+"; a literal "+" is already escaped as %2B, so this is safe
    const query = params.toString().replace(/\+/g, "%20");
    window.history.replaceState(window.history.state, "", window.location.pathname + (query ? "?" + query : "") + window.location.hash);
}
