// A better picture for the web viewer: a sun with shadows over the whole factory, softer fill
// light and full screen resolution. Emulate3D's own display settings only drive its own window,
// so this is our version for the browser. "Simple" is the viewer as delivered (faster).
(function () {
    'use strict';

    const done = new WeakSet();   // meshes already prepared for shadows
    let lit = null;               // the viewer light set up so far (a reload makes a new one)
    let litRich = null;
    let original = null;          // light values to go back to for "Simple"

    const hemisphere = viewer => viewer.scene.children.find(o => o.isHemisphereLight);

    function factoryBox(viewer) {
        const box = new THREE.Box3();
        viewer.scene.updateMatrixWorld(true);
        viewer.scene.traverse(node => {
            if (/^Floor_(Hall|Warehouse)$/.test(node.name)) box.expandByObject(node);
        });
        return box.isEmpty() ? null : box;
    }

    function prepareMeshes(viewer, rich) {
        viewer.scene.traverse(mesh => {
            if (!mesh.isMesh || !mesh.material) return;
            // Textured parts (boxes, pallets) count as transparent to the viewer and would cast none.
            if (rich && mesh.name && mesh.material.opacity >= 1) mesh.castShadow = mesh.receiveShadow = true;
            if (!done.has(mesh)) {
                done.add(mesh);
                mesh.material.needsUpdate = true;
            }
        });
    }

    function setLights(viewer, rich) {
        const sun = viewer.light, fill = hemisphere(viewer);
        if (sun !== lit) {
            original = {
                sun: { color: sun.color.clone(), intensity: sun.intensity, position: sun.position.clone() },
                fill: { color: fill.color.clone(), ground: fill.groundColor.clone(), intensity: fill.intensity }
            };
        }
        if (!rich) {
            sun.color.copy(original.sun.color);
            sun.intensity = original.sun.intensity;
            sun.position.copy(original.sun.position);
            fill.color.copy(original.fill.color);
            fill.groundColor.copy(original.fill.ground);
            fill.intensity = original.fill.intensity;
            return true;
        }

        const box = factoryBox(viewer);
        if (!box) return false; // the floors are still loading

        fill.color.set(0xffffff);
        fill.groundColor.set(0x3a3a40);
        fill.intensity = 0.38;

        const centre = box.getCenter(new THREE.Vector3());
        const radius = box.getSize(new THREE.Vector3()).length() / 2 + 4;
        sun.color.setRGB(1, 0.96, 0.9);
        sun.intensity = 0.7;
        sun.position.set(-0.45, 1, 0.3).normalize().multiplyScalar(60).add(centre);
        sun.target.position.copy(centre);
        viewer.scene.add(sun.target);
        sun.target.updateMatrixWorld(true);

        Object.assign(sun.shadow.camera, { left: -radius, right: radius, top: radius, bottom: -radius, near: 1, far: 140 });
        sun.shadow.camera.updateProjectionMatrix();
        sun.shadow.mapSize.set(2048, 2048);
        sun.shadow.bias = -0.0004;
        sun.shadow.radius = 2;
        if (sun.shadow.map) {
            sun.shadow.map.dispose();
            sun.shadow.map = null;
        }
        return true;
    }

    // Safe to call often: it only does work when something changed.
    function apply(viewer, rich) {
        if (!viewer?.light || !hemisphere(viewer)) return;
        if (viewer.light !== lit || rich !== litRich) {
            if (!setLights(viewer, rich)) return;
            lit = viewer.light;
            litRich = rich;

            const renderer = viewer.renderer;
            renderer.setPixelRatio(rich ? Math.min(window.devicePixelRatio, 2) : 1);
            renderer.setSize(viewer.parent.clientWidth, viewer.parent.clientHeight);
            viewer.shadows = rich;
            renderer.shadowMap.enabled = rich;
            renderer.shadowMap.autoUpdate = rich;
            renderer.shadowMap.type = THREE.PCFSoftShadowMap;
            // Materials must be rebuilt when shadows are switched on or off.
            viewer.scene.traverse(o => { if (o.material) o.material.needsUpdate = true; });
        }
        prepareMeshes(viewer, rich); // also picks up boxes that appear while running
    }

    window.Display = { apply };
})();
