// Thin ThreeJS layer. All meshing and the choice of what to draw is done in C#; this file only renders.
// Math coordinates are used directly: z is up (camera.up = +z).
import * as THREE from "three";
import { TrackballControls } from "three/addons/controls/TrackballControls.js";
import { LineSegments2 } from "three/addons/lines/LineSegments2.js";
import { LineSegmentsGeometry } from "three/addons/lines/LineSegmentsGeometry.js";
import { LineMaterial } from "three/addons/lines/LineMaterial.js";

let host, renderer, scene, camera, controls, resizeObserver;
let mesh = null;          // the drawn triangles (non-indexed: 3 vertices per triangle, flat colours)
let wire = null;          // edges of the triangles, child of `mesh`
let features = null;      // feature curves (where two surfaces meet) as thick lines, child of the scene
let wireVisible = true;
let boxLines = null;      // the input box
let lastBox = null;       // [x0, x1, y0, y1, z0, z1] of the current box, for resetView
let fitted = false;
let highlight = null;     // overlay of the selected / hovered surface (child of `mesh`)
let picker = null;        // .NET object told about clicked triangles (OnTrianglePicked), or null when picking is off
let pressX = 0, pressY = 0, pressId = -1, pressMoved = false;
let prober = null;        // .NET object asked for the probe text (OnProbe), or null when the probe is off
let probeTip = null;      // the probe's tooltip (pointer-events: none, so it never takes an event from the trackball)
let probeAt = null;       // client position waiting for a probe (at most one raycast per frame), or null
let probeShownAt = null;  // client position of the shown tooltip, or null
let probeSeq = 0;         // answers of older probes are dropped
const raycaster = new THREE.Raycaster();
let clipPlanes = [];      // the exact cut: one THREE.Plane the surface is clipped at, or none
let triad = null;         // the axis triad in the bottom-right corner: { scene, camera } (as in ParaView)
let triadSize = 120;       // its square in CSS pixels (smaller on phones)
const highlightMaterial = new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: 0.35, side: THREE.DoubleSide, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
const highlightEdgeMaterial = new THREE.LineBasicMaterial({ color: 0xffffff });

const material = new THREE.MeshLambertMaterial({ vertexColors: true, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 });
// smooth shading (2026-12-22): the same colours with a white Blinn-Phong highlight (gloss, as ParaView's Specular);
// the level shader adds the same term itself (uGloss, uShininess)
const glossyMaterial = new THREE.MeshPhongMaterial({ vertexColors: true, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 });
let gloss = 0.3;
const wireMaterial = new THREE.LineBasicMaterial({ color: 0x000000, transparent: true, opacity: 0.35 });
// feature curves: WebGL draws plain lines 1 px wide whatever linewidth says, so the fat lines of the addons
// (screen-space quads; width in CSS pixels, resolution set in resize)
const featureMaterial = new LineMaterial({ color: 0x0b0e12, linewidth: 2.5 });
featureMaterial.clipping = true;

// ---- levels of a function (as in the 2D project ThreeChartDemo) ----
// The value of the function, normalised to 0..1 per vertex in C#, is a vertex attribute; the GPU interpolates it and the
// fragment shader quantises it to 16 levels with a uniform palette: no texture, so the level borders are exactly sharp.
// Optionally (uContours) thin anti-aliased lines are drawn on the level borders, from screen-space derivatives (fwidth).
// A negative value means undefined (grey). Lighting: the flat normal from the derivatives of the view position, lit
// from the camera side, close to the Lambert material of the surface colours.
const LEVELS = 16;
const LEVEL_STOPS = [                     // viridis (sRGB); MeshView.LevelStops has the same values (legend)
    [0.267, 0.005, 0.329],
    [0.231, 0.322, 0.546],
    [0.128, 0.567, 0.551],
    [0.369, 0.789, 0.383],
    [0.993, 0.906, 0.144],
];

function levelColor(t) {
    const x = Math.min(Math.max(t, 0), 1) * (LEVEL_STOPS.length - 1);
    const i = Math.min(Math.floor(x), LEVEL_STOPS.length - 2);
    const f = x - i;
    const a = LEVEL_STOPS[i], b = LEVEL_STOPS[i + 1];
    return [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f, a[2] + (b[2] - a[2]) * f];
}

const levelMaterial = new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    clipping: true,                       // the exact cut (clipping_planes chunks below)
    polygonOffset: true,
    polygonOffsetFactor: 1,
    polygonOffsetUnits: 1,
    uniforms: {
        // the stops are sRGB: converted to the linear working space, the renderer encodes them back (colorspace_fragment)
        uPalette: {
            value: Array.from({ length: LEVELS }, (_, i) => {
                const c = new THREE.Color().setRGB(...levelColor((i + 0.5) / LEVELS), THREE.SRGBColorSpace);
                return new THREE.Vector3(c.r, c.g, c.b);
            }),
        },
        uContours: { value: 0.0 },        // off by default, as ViewOptions.Contours
        uLineWidth: { value: 1.0 },       // in framebuffer pixels, scaled by the pixel ratio in resize()
        uContinuous: { value: 0.0 },      // continuous viridis instead of 16 levels (2026-12-22)
        uStops: { value: LEVEL_STOPS.map(c => new THREE.Vector3(...c)) },   // the viridis stops in sRGB
        uSmooth: { value: 0.0 },          // smooth shading: the normal attribute instead of the flat normal
        uGloss: { value: 0.3 },           // smooth shading: strength of the white highlight (0 = matte)
        uShininess: { value: 38.0 },      // its sharpness (Blinn-Phong exponent)
    },
    vertexShader: /* glsl */ `
        attribute float value;
        varying float vT;
        varying vec3 vViewPos;
        varying vec3 vNormal;
        #include <clipping_planes_pars_vertex>
        void main() {
            vT = value;
            vec4 mvPosition = modelViewMatrix * vec4(position, 1.0);
            vViewPos = mvPosition.xyz;
            vNormal = normalMatrix * normal;
            gl_Position = projectionMatrix * mvPosition;
            #include <clipping_planes_vertex>
        }
    `,
    fragmentShader: /* glsl */ `
        #ifndef OPACITY
        #define OPACITY 1.0
        #endif
        uniform vec3 uPalette[${LEVELS}];
        uniform float uContours;
        uniform float uLineWidth;
        uniform float uSmooth;
        uniform float uContinuous;
        uniform vec3 uStops[${LEVEL_STOPS.length}];
        uniform float uGloss;
        uniform float uShininess;
        varying float vT;
        varying vec3 vViewPos;
        varying vec3 vNormal;
        #include <clipping_planes_pars_fragment>
        void main() {
            #include <clipping_planes_fragment>
            vec3 color;
            if (vT < -1000.0) {
                color = vec3(0.30);                                     // undefined
            } else {
                float x = clamp(vT, 0.0, 1.0) * ${LEVELS}.0;
                if (uContinuous > 0.5) {
                    // continuous: interpolated between the stops in sRGB (as the levels' colours are), then to linear
                    float s = clamp(vT, 0.0, 1.0) * ${LEVEL_STOPS.length - 1}.0;
                    int i = int(min(floor(s), ${LEVEL_STOPS.length - 2}.0));
                    vec3 c = mix(uStops[i], uStops[i + 1], s - float(i));
                    color = mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
                } else {
                    int level = int(min(floor(x), ${LEVELS - 1}.0));
                    color = uPalette[level];
                }
                if (uContours > 0.5) {
                    float n = floor(x + 0.5);                            // nearest level border
                    if (n > 0.5 && n < ${LEVELS - 1}.5) {
                        float w = max(fwidth(x), 1e-5);
                        float dist = abs(x - n) / w;                     // distance to the border in pixels
                        float line = 1.0 - smoothstep(0.5 * uLineWidth, 0.5 * uLineWidth + 1.0, dist);
                        color = mix(color, vec3(0.02), 0.55 * line);
                    }
                }
            }
            // flat: the normal of the triangle from the derivatives; smooth: the interpolated normals sent by C#
            vec3 normal = uSmooth > 0.5 ? normalize(vNormal) : normalize(cross(dFdx(vViewPos), dFdy(vViewPos)));
            vec3 toLight = normalize(vec3(0.3, 0.6, 1.0));
            float light = 0.45 + 0.75 * abs(dot(normal, toLight));
            vec3 shaded = color * light;
            #ifndef NO_GLOSS
            if (uSmooth > 0.5 && uGloss > 0.0) {
                // Blinn-Phong highlight, white; the normal turned towards the viewer (double-sided surfaces)
                vec3 toEye = normalize(-vViewPos);
                vec3 n = dot(normal, toEye) < 0.0 ? -normal : normal;
                float spec = pow(max(dot(n, normalize(toLight + toEye)), 0.0), uShininess);
                shaded += vec3(uGloss * spec);
            }
            #endif
            gl_FragColor = vec4(shaded, OPACITY);
            #include <colorspace_fragment>
        }
    `,
});

// the model's boundary while isosurfaces are shown (2026-12-22): see-through (same shader and uniforms, so contours and
// line width follow) or not drawn at all; the isosurfaces themselves use levelMaterial
const levelGlassMaterial = new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    clipping: true,
    uniforms: levelMaterial.uniforms,
    vertexShader: levelMaterial.vertexShader,
    fragmentShader: levelMaterial.fragmentShader,
    defines: { OPACITY: "0.22" },
    transparent: true,
    depthWrite: false,
});
const hiddenMaterial = new THREE.MeshBasicMaterial({ visible: false });
// the isosurfaces: flat-shaded, so no gloss (a highlight would light single facets)
const levelIsoMaterial = new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    clipping: true,
    polygonOffset: true,
    polygonOffsetFactor: 1,
    polygonOffsetUnits: 1,
    uniforms: levelMaterial.uniforms,
    vertexShader: levelMaterial.vertexShader,
    fragmentShader: levelMaterial.fragmentShader,
    defines: { NO_GLOSS: "" },
});
let isoPreferred = false;   // the probe takes an isosurface behind a see-through or hidden boundary

export function init(hostElement) {
    host = hostElement;

    renderer = new THREE.WebGLRenderer({ antialias: true });
    renderer.localClippingEnabled = true;     // the exact cut clips the surface materials (not the box or the triad)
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

    // picking: a click (pointer up within 5 px of where it went down) is not a drag of the trackball
    const canvas = renderer.domElement;
    canvas.addEventListener("pointerdown", e => {
        if (!e.isPrimary || e.button !== 0) { pressId = -1; return; }
        pressX = e.clientX; pressY = e.clientY; pressId = e.pointerId; pressMoved = false;
    }, { capture: true });
    canvas.addEventListener("pointermove", e => {
        if (e.pointerId === pressId && Math.hypot(e.clientX - pressX, e.clientY - pressY) > 5) pressMoved = true;
    }, { capture: true });
    canvas.addEventListener("pointerup", e => {
        if (e.pointerId !== pressId) return;
        pressId = -1;
        if (!pressMoved) {
            pick(e.clientX, e.clientY);
            if (prober) probeAt = { x: e.clientX, y: e.clientY };     // a tap shows the value (touch screens have no hover)
        }
    }, { capture: true });
    canvas.style.cursor = "";

    // the probe: hover with no button pressed asks for the value under the cursor; pressing (a drag of the trackball),
    // the wheel and leaving the view hide it. The listeners only watch: the trackball gets every event as before.
    canvas.addEventListener("pointermove", e => {
        if (!prober) return;
        if (e.buttons !== 0) { hideProbe(); return; }
        if (e.pointerType !== "touch") probeAt = { x: e.clientX, y: e.clientY };
    }, { capture: true, passive: true });
    canvas.addEventListener("pointerdown", () => hideProbe(), { capture: true, passive: true });
    // a lifted finger leaves at once: a tapped value stays until the next touch
    canvas.addEventListener("pointerleave", e => { if (e.pointerType !== "touch") hideProbe(); }, { capture: true, passive: true });
    canvas.addEventListener("wheel", () => hideProbe(), { capture: true, passive: true });
    probeTip = document.createElement("div");
    probeTip.style.cssText = "position:absolute; display:none; pointer-events:none; z-index:5; padding:5px 8px; border-radius:6px;"
        + " background:#18202aee; border:1px solid #30363d; color:#d6dde6; font:12px/1.45 Consolas, monospace; white-space:pre;"
        + " box-shadow:0 2px 8px #0008;";
    host.appendChild(probeTip);

    triad = createTriad();

    resizeObserver = new ResizeObserver(resize);
    resizeObserver.observe(host);
    window.addEventListener("resize", resize);

    resize();
    renderer.setAnimationLoop(render);
}

function render() {
    if (probeAt) { const at = probeAt; probeAt = null; probe(at.x, at.y); }
    controls.update();
    renderer.render(scene, camera);
    renderTriad();
}

// ---- axis triad: x, y, z arrows in the bottom-right corner that turn with the camera (as in ParaView) ----

const TRIAD_COLORS = [0xe5534b, 0x57ab5a, 0x539bf5];     // x red, y green, z blue

function createTriad() {
    const tScene = new THREE.Scene();
    const tCamera = new THREE.OrthographicCamera(-1.55, 1.55, 1.55, -1.55, 0.1, 10);
    tScene.add(new THREE.AmbientLight(0xffffff, 1.1));
    const light = new THREE.DirectionalLight(0xffffff, 1.6);
    light.position.set(0.4, 0.7, 1);
    tCamera.add(light);
    tScene.add(tCamera);

    const shaft = new THREE.CylinderGeometry(0.085, 0.085, 0.72, 20);
    const head = new THREE.ConeGeometry(0.19, 0.38, 24);
    shaft.translate(0, 0.36, 0);           // from the origin along +y (cylinders and cones point along y)
    head.translate(0, 0.91, 0);
    const toAxis = [new THREE.Euler(0, 0, -Math.PI / 2), new THREE.Euler(0, 0, 0), new THREE.Euler(Math.PI / 2, 0, 0)];
    const dirs = [new THREE.Vector3(1, 0, 0), new THREE.Vector3(0, 1, 0), new THREE.Vector3(0, 0, 1)];
    ["x", "y", "z"].forEach((name, i) => {
        const mat = new THREE.MeshLambertMaterial({ color: TRIAD_COLORS[i] });
        const arrow = new THREE.Group();
        arrow.add(new THREE.Mesh(shaft, mat), new THREE.Mesh(head, mat));
        arrow.rotation.copy(toAxis[i]);
        tScene.add(arrow);
        const label = triadLabel(name, TRIAD_COLORS[i]);
        label.position.copy(dirs[i]).multiplyScalar(1.33);
        tScene.add(label);
    });
    tScene.add(new THREE.Mesh(new THREE.SphereGeometry(0.13, 20, 14), new THREE.MeshLambertMaterial({ color: 0xc9d6e3 })));
    return { scene: tScene, camera: tCamera };
}

function triadLabel(text, color) {
    const c = document.createElement("canvas");
    c.width = c.height = 64;
    const g = c.getContext("2d");
    g.font = "bold 44px system-ui, 'Segoe UI', sans-serif";
    g.textAlign = "center";
    g.textBaseline = "middle";
    g.fillStyle = "#" + new THREE.Color(color).getHexString();
    g.fillText(text, 32, 34);
    const texture = new THREE.CanvasTexture(c);
    texture.colorSpace = THREE.SRGBColorSpace;
    const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, depthTest: false }));
    sprite.scale.setScalar(0.5);
    return sprite;
}

/** Draws the triad over the scene: its camera looks at the origin from the main camera's direction, with its up. */
function renderTriad() {
    if (!triad) return;
    const size = triadSize, margin = 8;
    const w = renderer.domElement.clientWidth, h = renderer.domElement.clientHeight;
    if (w < size * 2 || h < size * 2) return;
    const tc = triad.camera;
    tc.position.subVectors(camera.position, controls.target).normalize().multiplyScalar(4);
    tc.up.copy(camera.up);
    tc.lookAt(0, 0, 0);
    renderer.autoClear = false;
    renderer.clearDepth();
    renderer.setScissorTest(true);
    renderer.setScissor(w - size - margin, margin, size, size);    // from the bottom left, in CSS pixels
    renderer.setViewport(w - size - margin, margin, size, size);
    renderer.render(triad.scene, tc);
    renderer.setScissorTest(false);
    renderer.setViewport(0, 0, w, h);
    renderer.autoClear = true;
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
    levelMaterial.uniforms.uLineWidth.value = 1.0 * renderer.getPixelRatio();   // same thickness on hi-dpi screens
    featureMaterial.resolution.set(w, h);
    controls.handleResize();             // the trackball maps the pointer to the canvas rectangle
    triadSize = isNarrow() ? 88 : 120;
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
/** The unit vector from the point the camera looks at towards the camera (the normal of a clip plane facing the view). */
export function getViewDirection() {
    const d = camera.position.clone().sub(controls.target).normalize();
    return [d.x, d.y, d.z];
}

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
 * both as raw bytes of float32 arrays. With valueBytes (3 floats per triangle: a function normalised to 0..1, outside that clamped,
 * below -1000 undefined) the triangles show the levels of that function instead of the colours. With quadratic = true every 4 triangles
 * are one face split through its edge midpoints (a P2 solution: (a, mab, mda), (mab, b, mbd), (mda, mbd, d), centre):
 * the lines then show only the face's own edges, each as two segments through its midpoint (curved for curved P2).
 * The exact cut: triangles from cutStart on are the cut plane, drawn without wireframe lines (only the surfaces get them,
 * plus outlineBytes, 6 floats per segment: where the plane meets the surface), and the surface materials are clipped at
 * plane [nx, ny, nz, c]; without it (null) nothing is clipped.
 * Triangles from isoStart on are isosurfaces (levels material, no lines); the triangles before them (the boundary and the
 * cut) are then drawn as boundary says: "solid", "transparent" or "hidden".
 */
export function setTriangles(positionBytes, colorBytes, valueBytes, quadratic, cutStart, outlineBytes, plane, isoStart, boundary, featureBytes, normalBytes) {
    clearMesh();
    setClipPlane(plane);
    const positions = asFloat32(positionBytes);
    if (positions.length === 0) return;
    const nTri = positions.length / 9;
    cutStart ??= nTri;

    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.BufferAttribute(new Float32Array(positions), 3));
    geometry.setAttribute("color", new THREE.BufferAttribute(new Float32Array(asFloat32(colorBytes)), 3));
    // smooth shading: the normals from C# (exact surface normals); otherwise flat (non-indexed: one normal per triangle)
    if (normalBytes && normalBytes.byteLength === positions.length * 4)
        geometry.setAttribute("normal", new THREE.BufferAttribute(new Float32Array(asFloat32(normalBytes)), 3));
    else geometry.computeVertexNormals();
    levelMaterial.uniforms.uSmooth.value = geometry.getAttribute("normal") && normalBytes ? 1.0 : 0.0;
    if (valueBytes) geometry.setAttribute("value", new THREE.BufferAttribute(new Float32Array(asFloat32(valueBytes)), 1));

    isoStart ??= nTri;
    isoPreferred = false;
    // see-through or hidden also while no isosurface exists (a level outside the values of this frame)
    if (valueBytes && (isoStart < nTri || (boundary && boundary !== "solid"))) {
        geometry.addGroup(0, isoStart * 3, 0);
        geometry.addGroup(isoStart * 3, (nTri - isoStart) * 3, 1);
        const outer = boundary === "hidden" ? hiddenMaterial : boundary === "transparent" ? levelGlassMaterial : levelMaterial;
        mesh = new THREE.Mesh(geometry, [outer, levelIsoMaterial]);
        isoPreferred = boundary === "hidden" || boundary === "transparent";
    } else mesh = new THREE.Mesh(geometry, valueBytes ? levelMaterial : normalBytes ? glossyMaterial : material);
    wire = new THREE.LineSegments(cutStart < nTri
        ? surfaceLines(positions.subarray(0, cutStart * 9), quadratic, outlineBytes)
        : quadratic ? faceEdges(positions) : new THREE.WireframeGeometry(geometry), wireMaterial);
    wire.visible = wireVisible && boundary !== "hidden";
    mesh.userData.isoStart = isoStart;
    mesh.add(wire);
    scene.add(mesh);
    if (featureBytes && featureBytes.byteLength > 0) {
        const g = new LineSegmentsGeometry();
        g.setPositions(asFloat32(featureBytes));
        // dark on the surface; light when the boundary is see-through or hidden (the lines then stand against the background)
        featureMaterial.color.set(isoPreferred ? 0xc9d1d9 : 0x0b0e12);
        features = new LineSegments2(g, featureMaterial);
        scene.add(features);
    }
    if (probeShownAt) probeAt = probeShownAt;     // the drawing changed under the tooltip: ask again
}

/**
 * New values for the triangles drawn last (an animation frame): the surface and the cut keep their geometry and lines, the
 * isosurfaces (triangles from isoStart on) are replaced by isoBytes (9 floats per triangle; null = none are shown).
 */
export function setValues(valueBytes, isoBytes) {
    if (!mesh) return;
    const old = mesh.geometry, head = mesh.userData.isoStart * 3;       // corners of the surface and the cut
    const values = asFloat32(valueBytes);
    if (!isoBytes) {
        const attribute = old.getAttribute("value");
        attribute.array.set(values);
        attribute.needsUpdate = true;
    } else {
        const iso = asFloat32(isoBytes), corners = head + iso.length / 3;
        const flat = new THREE.BufferGeometry();
        flat.setAttribute("position", new THREE.BufferAttribute(iso, 3));
        flat.computeVertexNormals();
        const join = (name, tail) => {
            const all = new Float32Array(corners * 3);
            all.set(old.getAttribute(name).array.subarray(0, head * 3));
            all.set(tail, head * 3);
            return new THREE.BufferAttribute(all, 3);
        };
        const geometry = new THREE.BufferGeometry();
        geometry.setAttribute("position", join("position", iso));
        geometry.setAttribute("normal", join("normal", flat.getAttribute("normal").array));
        geometry.setAttribute("value", new THREE.BufferAttribute(new Float32Array(values), 1));
        geometry.addGroup(0, head, 0);
        geometry.addGroup(head, corners - head, 1);
        mesh.geometry = geometry;
        old.dispose();
    }
    if (probeShownAt) probeAt = probeShownAt;     // the value under the tooltip changed: ask again
}

/**
 * The exact cut: lines only on the surface triangles (the first cutStart), none inside the cut plane, plus its outline
 * (where the plane meets the surface).
 */
function surfaceLines(surface, quadratic, outlineBytes) {
    let lines;
    if (quadratic) {
        const f = faceEdges(surface);
        lines = f.getAttribute("position").array;
        f.dispose();
    } else {
        const g = new THREE.BufferGeometry();
        g.setAttribute("position", new THREE.BufferAttribute(new Float32Array(surface), 3));
        const w = new THREE.WireframeGeometry(g);
        lines = w.getAttribute("position").array;
        g.dispose(); w.dispose();
    }
    const outline = outlineBytes ? asFloat32(outlineBytes) : new Float32Array(0);
    const all = new Float32Array(lines.length + outline.length);
    all.set(lines, 0);
    all.set(outline, lines.length);
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.BufferAttribute(all, 3));
    return geometry;
}

/** The plane [nx, ny, nz, c] the surface materials are clipped at (kept where n·p + c ≥ 0), or none (null). */
function setClipPlane(plane) {
    clipPlanes = plane ? [new THREE.Plane(new THREE.Vector3(plane[0], plane[1], plane[2]), plane[3])] : [];
    for (const m of [material, glossyMaterial, levelMaterial, levelIsoMaterial, levelGlassMaterial, wireMaterial, highlightMaterial, highlightEdgeMaterial, featureMaterial]) m.clippingPlanes = clipPlanes;
}

/**
 * The edges of faces drawn as 4 triangles each: per face 6 segments (vertex – midpoint – vertex on each edge). A segment
 * shared by two faces is kept once (as WireframeGeometry does for P1): the lines are transparent, twice drawn looks darker.
 */
function faceEdges(p) {
    const lines = new Float32Array(p.length / 36 * 36);
    const seen = new Set();
    const key = (i) => `${p[i]},${p[i + 1]},${p[i + 2]}`;
    // per face, (triangle, corner) pairs: tri0 0-1, tri1 0-1, tri1 1-2, tri2 1-2, tri2 2-0, tri0 2-0
    const pairs = [[0, 0, 0, 1], [1, 0, 1, 1], [1, 1, 1, 2], [2, 1, 2, 2], [2, 2, 2, 0], [0, 2, 0, 0]];
    let o = 0;
    for (let f = 0; f < p.length; f += 36) {
        for (const [t0, c0, t1, c1] of pairs) {
            const i = f + t0 * 9 + c0 * 3, j = f + t1 * 9 + c1 * 3;
            const ki = key(i), kj = key(j);
            const k = ki < kj ? ki + "|" + kj : kj + "|" + ki;
            if (seen.has(k)) continue;
            seen.add(k);
            lines[o++] = p[i]; lines[o++] = p[i + 1]; lines[o++] = p[i + 2];
            lines[o++] = p[j]; lines[o++] = p[j + 1]; lines[o++] = p[j + 2];
        }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute("position", new THREE.BufferAttribute(lines.slice(0, o), 3));
    return g;
}

function clearMesh() {
    clearHighlight();
    if (features) {
        scene.remove(features);
        features.geometry.dispose();
        features = null;
    }
    if (!mesh) return;
    scene.remove(mesh);
    mesh.geometry.dispose();
    if (wire) wire.geometry.dispose();
    mesh = null;
    wire = null;
}

// ---- picking surfaces (FEM boundary conditions) ----

/** Picking on (a DotNetObjectReference with OnTrianglePicked(index), -1 for a click beside the model) or off (null). */
export function setPicking(dotNetRef) {
    picker = dotNetRef;
    if (renderer) renderer.domElement.style.cursor = picker ? "crosshair" : "";
}

function pick(clientX, clientY) {
    if (!picker || !mesh) return;
    const hit = hitAt(clientX, clientY);
    picker.invokeMethodAsync("OnTrianglePicked", hit ? hit.faceIndex : -1);   // -1: beside the model
}

/**
 * The first hit of the drawn triangles under a client position that is not clipped away and not on a hidden boundary,
 * or null. With preferIso, an isosurface behind a see-through boundary wins (the probe).
 */
function hitAt(clientX, clientY, preferIso = false) {
    if (!mesh) return null;
    const rect = renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(((clientX - rect.left) / rect.width) * 2 - 1, -((clientY - rect.top) / rect.height) * 2 + 1);
    raycaster.setFromCamera(ndc, camera);
    // the raycaster does not know the clip plane, nor invisible materials
    const shown = (h) => h.faceIndex !== undefined
        && clipPlanes.every(p => p.distanceToPoint(h.point) >= -1e-9)
        && (!Array.isArray(mesh.material) || mesh.material[h.face.materialIndex].visible);
    const hits = raycaster.intersectObject(mesh, false).filter(shown);
    if (preferIso && isoPreferred) {
        const iso = hits.find(h => h.face.materialIndex === 1);
        if (iso) return iso;
    }
    return hits[0] ?? null;
}

// ---- the probe: the value under the cursor (2026-12-22) ----

/** Probe on (a DotNetObjectReference with OnProbe(triangle, w0, w1, w2, x, y, z) returning the text, or null) or off (null). */
export function setProbe(dotNetRef) {
    prober = dotNetRef;
    if (!prober) hideProbe();
}

function hideProbe() {
    probeSeq++;
    probeAt = null;
    probeShownAt = null;
    if (probeTip) probeTip.style.display = "none";
}

const probeTriangle = new THREE.Triangle();
const probeBary = new THREE.Vector3();

function probe(clientX, clientY) {
    if (!prober) return;
    const hit = hitAt(clientX, clientY, true);
    if (!hit) { hideProbe(); return; }
    // barycentric coordinates of the point in its drawn triangle
    const p = mesh.geometry.getAttribute("position");
    const i = hit.faceIndex * 3;
    probeTriangle.setFromAttributeAndIndices(p, i, i + 1, i + 2);
    probeTriangle.getBarycoord(hit.point, probeBary);
    const seq = ++probeSeq;
    prober.invokeMethodAsync("OnProbe", hit.faceIndex, probeBary.x, probeBary.y, probeBary.z, hit.point.x, hit.point.y, hit.point.z)
        .then(text => {
            if (seq !== probeSeq) return;     // the pointer moved on, or the probe was hidden meanwhile
            if (!text) { hideProbe(); return; }
            showProbe(text, clientX, clientY);
        })
        .catch(() => { if (seq === probeSeq) hideProbe(); });
}

/** The tooltip beside the pointer, kept inside the view. */
function showProbe(text, clientX, clientY) {
    probeTip.textContent = text;
    probeTip.style.display = "block";
    const rect = host.getBoundingClientRect();
    const w = probeTip.offsetWidth, h = probeTip.offsetHeight;
    let left = clientX - rect.left + 16, top = clientY - rect.top + 16;
    if (left + w > rect.width - 4) left = clientX - rect.left - 16 - w;
    if (top + h > rect.height - 4) top = clientY - rect.top - 16 - h;
    probeTip.style.left = Math.max(4, left) + "px";
    probeTip.style.top = Math.max(4, top) + "px";
    probeShownAt = { x: clientX, y: clientY };
}

/**
 * Highlights the drawn triangles given by their indices (raw int32 bytes; empty = none): a light overlay with outlines,
 * over both materials (surface colours and levels).
 */
export function setHighlight(indexBytes) {
    clearHighlight();
    if (!mesh || !indexBytes || indexBytes.byteLength === 0) return;
    const idx = indexBytes.byteOffset % 4 === 0
        ? new Int32Array(indexBytes.buffer, indexBytes.byteOffset, indexBytes.byteLength / 4)
        : new Int32Array(indexBytes.slice().buffer);
    const src = mesh.geometry.getAttribute("position").array;
    const pos = new Float32Array(idx.length * 9);
    for (let k = 0; k < idx.length; k++) pos.set(src.subarray(idx[k] * 9, idx[k] * 9 + 9), k * 9);
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.BufferAttribute(pos, 3));
    highlight = new THREE.Mesh(geometry, highlightMaterial);
    highlight.renderOrder = 1;
    const edges = new THREE.LineSegments(new THREE.EdgesGeometry(geometry, 30), highlightEdgeMaterial);
    highlight.add(edges);
    mesh.add(highlight);
}

function clearHighlight() {
    if (!highlight) return;
    highlight.parent?.remove(highlight);
    highlight.geometry.dispose();
    highlight.children.forEach(c => c.geometry.dispose());
    highlight = null;
}

/** Scrolls the element with this id into view (the panel row of a picked surface). */
export function scrollToElement(id) {
    document.getElementById(id)?.scrollIntoView({ block: "nearest", behavior: "smooth" });
}

/** The gloss of smooth shading: 0 (matte) .. 1 (strong, sharp highlight), as ParaView's Specular. */
export function setGloss(value) {
    gloss = Math.min(Math.max(value, 0), 1);
    const shininess = 20 + 60 * gloss;                    // a stronger highlight is also a sharper one
    levelMaterial.uniforms.uGloss.value = gloss;
    levelMaterial.uniforms.uShininess.value = shininess;
    // three's Phong normalises the highlight ((shininess / 2 + 1) / 4π) and the camera light has intensity 1.9: scaled so
    // the surface colours get the same highlight as the level shader's plain gloss · (n·h)^shininess
    glossyMaterial.specular.setScalar(gloss / (1.9 * 0.25 * (0.5 * shininess + 1) / Math.PI));
    glossyMaterial.shininess = shininess;
}
setGloss(gloss);

/** Continuous colours (viridis) instead of the 16 levels. */
export function setContinuous(on) {
    levelMaterial.uniforms.uContinuous.value = on ? 1.0 : 0.0;
}

/** Contour lines on the level borders of a function on or off. */
export function setContours(visible) {
    levelMaterial.uniforms.uContours.value = visible ? 1.0 : 0.0;
}

export function setWireframe(visible) {
    wireVisible = visible;
    if (wire) wire.visible = visible && !(Array.isArray(mesh?.material) && mesh.material[0] === hiddenMaterial);
}

export function dispose() {
    if (!renderer) return;
    renderer.setAnimationLoop(null);
    resizeObserver?.disconnect();
    window.removeEventListener("resize", resize);
    clearMesh();
    triad?.scene.traverse(o => { o.geometry?.dispose(); o.material?.map?.dispose(); o.material?.dispose(); });
    triad = null;
    controls.dispose();
    renderer.dispose();
    renderer.domElement.remove();
    renderer = null;
}

/** Offers a text as a file download (the saved inputs). */
export function downloadText(fileName, text) {
    download(fileName, new Blob([text], { type: "application/json" }));
}

/** The same for binary data (a Uint8Array). */
export function downloadBytes(fileName, bytes) {
    download(fileName, new Blob([bytes], { type: "application/octet-stream" }));
}

function download(fileName, blob) {
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = fileName;
    document.body.append(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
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
