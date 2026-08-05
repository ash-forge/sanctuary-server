// Project Sanctuary 3D VRM Avatar Stage
let scene, camera, renderer, currentVrm;

function initVrmStage(canvasId) {
    const canvas = document.getElementById(canvasId);
    if (!canvas) return;

    scene = new THREE.Scene();
    camera = new THREE.PerspectiveCamera(30, canvas.clientWidth / canvas.clientHeight, 0.1, 20.0);
    camera.position.set(0.0, 1.4, 1.2);

    renderer = new THREE.WebGLRenderer({ canvas: canvas, alpha: true, antialias: true });
    renderer.setSize(canvas.clientWidth, canvas.clientHeight);
    renderer.setPixelRatio(window.devicePixelRatio);

    const light = new THREE.DirectionalLight(0xffffff, 1.0);
    light.position.set(1.0, 1.0, 1.0).normalize();
    scene.add(light);

    const ambientLight = new THREE.AmbientLight(0xffffff, 0.4);
    scene.add(ambientLight);

    animate();
}

function animate() {
    requestAnimationFrame(animate);
    if (currentVrm) {
        currentVrm.update(0.016);
    }
    if (renderer && scene && camera) {
        renderer.render(scene, camera);
    }
}

function setVrmExpression(name, value = 1.0) {
    if (currentVrm && currentVrm.expressionManager) {
        currentVrm.expressionManager.setValue(name, value);
    }
}

window.initVrmStage = initVrmStage;
window.setVrmExpression = setVrmExpression;
