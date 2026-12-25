// Camera views, transitions and panels on top of Emulate3D's WebGL viewer.

// Emulate3D's Viewer.js uses a global called `viewer` that the page must declare.
var viewer = null;

(function () {
    'use strict';

    const VIEWS = ['overview', 'production', 'warehouse'];
    const AUTO_SECONDS = 10;   // time on each view in Auto
    const IDLE_SECONDS = 30;   // after a manual camera move, ease back to the view
    const $ = id => document.getElementById(id);

    // Default camera for each view, described by the model objects it should frame
    // (so no coordinates are hard-coded). turn/tilt in degrees; turn is measured from
    // the production side of the hall, tilt from the floor.
    const DEFAULTS = {
        overview: { names: /^Floor_(Warehouse|Hall)$/, turn: 0, tilt: 48, zoom: 0.88 },
        production: { names: /^(Machine2?|Palletizer[12]|MachineOutfeed2?)$/, turn: -30, tilt: 34, zoom: 1.05 },
        warehouse: { names: /^Floor_Warehouse$/, turn: 30, tilt: 42, zoom: 0.85 }
    };

    let current = 'overview';
    let saved = {};             // camera positions saved by the user
    const defaults = {};        // computed from the model
    let flight = null;          // running camera transition
    let offset = { x: 0, y: 0 };   // shifts the picture so the panel does not cover the subject
    let lastTouch = 0;
    let moved = false;          // the user moved the camera by hand
    let autoTimer = null;
    let session = null;
    let seconds = 0;
    let richDisplay = localStorage.getItem('display') !== 'simple';

    function showDisplay() {
        $('display').textContent = 'Display: ' + (richDisplay ? 'High' : 'Simple');
    }

    // ---------- viewer ----------

    async function connect() {
        const waiting = $('waiting');
        for (;;) {
            const state = await viewerState();
            if (state === 'on') break;
            waiting.textContent = state === 'off'
                ? 'Emulate3D answers, but the 3D viewer is off. Switch on the WebGL Interface.'
                : 'Waiting for Emulate3D (is the model open and the Web Server on?)';
            setLink('warning', 'Not connected');
            await new Promise(r => setTimeout(r, 3000));
        }
        start();
    }

    // 'on', 'off', 'unreachable' (Emulate3D) or 'down' (our own server).
    // Never ask for Model.dat here: each such request makes a new viewer session.
    async function viewerState() {
        try {
            return (await (await fetch('/status', { cache: 'no-store' })).json()).viewer;
        } catch {
            return 'down';
        }
    }

    function start() {
        // Tablets would otherwise steer the camera by tilting the device.
        Demo3D.Viewer.prototype.IsMobile = () => false;
        // VR is not used, and the viewer's VR set-up throws here.
        Demo3D.Viewer.prototype.initialiseVR = () => {};

        viewer = new Demo3D.Viewer($('scene'));
        viewer.live = true;
        viewer.shadows = false;
        viewer.followDemo3DCamera = false;

        viewer.onrender = () => {
            frame(performance.now());
            viewer.render();
        };

        viewer.loadModel('/Model.dat', () => {
            $('waiting').hidden = true;
            setLink('good', 'Live');
            session = viewer.rawScene.Session;
            // The default near limit (0.1 m) makes the floors flicker in stripes from far away.
            viewer.camera.near = 1;
            frameWhenLoaded(0);
        });
    }

    // Mesh files arrive after the scene list, so wait until the floors have a size.
    function frameWhenLoaded(attempt) {
        let ready = true;
        for (const name of VIEWS) {
            const view = defaultView(name);
            if (view) defaults[name] = view; else ready = false;
        }
        if (!ready && attempt < 40) {
            setTimeout(() => frameWhenLoaded(attempt + 1), 250);
            return;
        }
        if (!ready) toast('Could not frame some views. Use Edit views to set them.');
        go(current, true);
        Display.apply(viewer, richDisplay);
    }

    function boxOf(pattern) {
        const box = new THREE.Box3();
        viewer.scene.updateMatrixWorld(true);
        viewer.scene.traverse(node => {
            if (pattern.test(node.name)) box.expandByObject(node);
        });
        return box.isEmpty() ? null : box;
    }

    function defaultView(name) {
        const spec = DEFAULTS[name];
        const box = boxOf(spec.names);
        const hall = boxOf(/^Floor_Hall$/);
        const store = boxOf(/^Floor_Warehouse$/);
        if (!box) return null;

        const target = box.getCenter(new THREE.Vector3());
        const radius = box.getSize(new THREE.Vector3()).length() / 2;
        // "Front" is the side from the warehouse towards the production hall.
        let front = 0;
        if (hall && store) {
            const a = hall.getCenter(new THREE.Vector3());
            const b = store.getCenter(new THREE.Vector3());
            front = Math.round(Math.atan2(a.x - b.x, a.z - b.z) / (Math.PI / 2)) * (Math.PI / 2);
        }
        const azimuth = front + spec.turn * Math.PI / 180;
        const tilt = spec.tilt * Math.PI / 180;
        const fov = viewer.camera.fov * Math.PI / 360;
        const narrow = Math.min(1, viewer.camera.aspect || 1);
        const distance = spec.zoom * radius / Math.sin(Math.atan(Math.tan(fov) * narrow));

        const position = new THREE.Vector3(
            Math.sin(azimuth) * Math.cos(tilt), Math.sin(tilt), Math.cos(azimuth) * Math.cos(tilt)
        ).multiplyScalar(distance).add(target);
        return { position: position.toArray(), target: target.toArray() };
    }

    // ---------- camera ----------

    const ease = t => t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
    const lerp = (a, b, t) => a + (b - a) * t;

    // How far to shift the picture so its centre sits in the middle of the free space.
    function panelOffset(name) {
        const panel = document.querySelector(`.panel[data-view="${name}"]`);
        const scene = $('scene');
        const w = scene.clientWidth, h = scene.clientHeight;
        const top = $('topbar').offsetHeight;
        let right = w, bottom = h - $('bar').offsetHeight;
        const sideOnRight = panel.classList.contains('panel-side') && panel.offsetWidth < w * 0.6;
        if (sideOnRight) right = panel.offsetLeft;
        else bottom = Math.max(panel.offsetTop, h * 0.45);
        return { x: (w - right) / 2, y: (h - top - bottom) / 2 };
    }

    // Swing from where the camera is now to the view, rotating around the target
    // instead of cutting in a straight line.
    function fly(view, instant) {
        const target = new THREE.Vector3().fromArray(view.target);
        const position = new THREE.Vector3().fromArray(view.position);
        const from = new THREE.Spherical().setFromVector3(viewer.camera.position.clone().sub(viewer.controls.target));
        const to = new THREE.Spherical().setFromVector3(position.clone().sub(target));
        let turn = to.theta - from.theta;
        turn = Math.atan2(Math.sin(turn), Math.cos(turn)); // shortest way round

        flight = {
            start: performance.now(),
            duration: instant ? 1 : Number($('duration').value) * 1000,
            fromTarget: viewer.controls.target.clone(), toTarget: target,
            from, to, turn,
            // pull back a little in the middle of a long move
            lift: viewer.controls.target.distanceTo(target) * 0.35,
            fromOffset: { ...offset }, toOffset: panelOffset(current),
            panelShown: false
        };
        if (instant) showPanel(current);
    }

    // The viewer's ground planes and the model's ground slab lie 1-3 mm under the factory
    // floors, which flickers from a distance. Sink them (in this page only, not in the model).
    let slab = null;
    function sinkGround() {
        if (!slab?.parent) slab = viewer.scene.getObjectByName('Floor_Ground');
        const [floor, underFloor] = viewer.scene.children;
        for (const [node, y] of [[floor, -0.101], [underFloor, -0.1], [slab, -0.05]]) {
            if (node && node.position.y !== y) {
                node.position.y = y;
                node.updateMatrix();
                node.updateMatrixWorld(true);
            }
        }
    }

    function frame(now) {
        const scene = $('scene');
        viewer.cameraNode = null;
        sinkGround();

        if (viewer.rawScene.Session !== session) {   // model was reset: the viewer reloaded
            session = viewer.rawScene.Session;
            const view = saved[current] || defaults[current];
            if (view) fly(view, true);
        }

        if (flight) {
            const t = Math.min(1, (now - flight.start) / flight.duration);
            const e = ease(t);
            const target = flight.fromTarget.clone().lerp(flight.toTarget, e);
            const spherical = new THREE.Spherical(
                lerp(flight.from.radius, flight.to.radius, e) + Math.sin(Math.PI * e) * flight.lift,
                lerp(flight.from.phi, flight.to.phi, e),
                flight.from.theta + flight.turn * e
            );
            viewer.camera.position.setFromSpherical(spherical).add(target);
            viewer.controls.target.copy(target);
            viewer.camera.lookAt(target);
            viewer.camera.updateMatrixWorld(true);
            offset = {
                x: lerp(flight.fromOffset.x, flight.toOffset.x, e),
                y: lerp(flight.fromOffset.y, flight.toOffset.y, e)
            };
            if (!flight.panelShown && t > 0.6) {
                flight.panelShown = true;
                showPanel(current);
            }
            if (t >= 1) flight = null;
        }

        const w = scene.clientWidth, h = scene.clientHeight;
        viewer.camera.setViewOffset(w, h, offset.x, offset.y, w, h);
    }

    function go(name, instant) {
        current = name;
        moved = false;
        for (const button of document.querySelectorAll('[data-go]')) {
            button.setAttribute('aria-current', String(button.dataset.go === name));
        }
        showPanel(null);
        const view = saved[name] || defaults[name];
        if (viewer && view) fly(view, instant);
        else showPanel(name);
    }

    function showPanel(name) {
        for (const panel of document.querySelectorAll('.panel')) {
            panel.classList.toggle('on', panel.dataset.view === name);
        }
    }

    // ---------- controls ----------

    function setAuto(on) {
        clearInterval(autoTimer);
        $('auto').setAttribute('aria-pressed', String(on));
        if (on) {
            autoTimer = setInterval(() => go(VIEWS[(VIEWS.indexOf(current) + 1) % VIEWS.length]), AUTO_SECONDS * 1000);
        }
    }

    function touched() {
        lastTouch = performance.now();
        moved = true;
        flight = null;
        setAuto(false);
        showPanel(current);
    }

    async function changeView(method, body) {
        const res = await fetch('/views/' + current, {
            method,
            headers: body ? { 'Content-Type': 'application/json' } : {},
            body: body ? JSON.stringify(body) : undefined
        });
        if (!res.ok) throw new Error(res.status);
        saved = await res.json();
    }

    function toast(text) {
        const el = $('toast');
        el.textContent = text;
        el.hidden = false;
        clearTimeout(toast.timer);
        toast.timer = setTimeout(() => { el.hidden = true; }, 2500);
    }

    function wire() {
        for (const button of document.querySelectorAll('[data-go]')) {
            button.addEventListener('click', () => { setAuto(false); go(button.dataset.go); });
        }
        showDisplay();
        $('display').addEventListener('click', () => {
            richDisplay = !richDisplay;
            localStorage.setItem('display', richDisplay ? 'high' : 'simple');
            showDisplay();
            Display.apply(viewer, richDisplay);
        });
        for (const button of document.querySelectorAll('[data-sim]')) {
            button.addEventListener('click', () => press(button));
        }
        $('auto').addEventListener('click', () => setAuto($('auto').getAttribute('aria-pressed') !== 'true'));
        $('edit').addEventListener('click', () => {
            const on = $('editor').hidden;
            $('editor').hidden = !on;
            $('edit').setAttribute('aria-pressed', String(on));
        });
        $('save').addEventListener('click', async () => {
            if (!viewer) return toast('Not connected yet.');
            const round = v => v.toArray().map(n => Math.round(n * 1000) / 1000);
            try {
                await changeView('POST', { position: round(viewer.camera.position), target: round(viewer.controls.target) });
                moved = false;
                toast(`Saved as the ${current} view.`);
            } catch {
                toast('Could not save. Is the server running?');
            }
        });
        $('restore').addEventListener('click', async () => {
            try {
                await changeView('DELETE');
                go(current);
                toast(`Default ${current} view restored.`);
            } catch {
                toast('Could not restore. Is the server running?');
            }
        });
        $('duration').addEventListener('input', () => {
            $('durationOut').textContent = Number($('duration').value).toFixed(1) + ' s';
        });
        for (const type of ['pointerdown', 'wheel']) {
            $('scene').addEventListener(type, touched, { capture: true, passive: true });
        }
        window.addEventListener('keydown', e => {
            const name = VIEWS[Number(e.key) - 1];
            if (name) { setAuto(false); go(name); }
        });
        // The bars wrap on narrow screens: keep the panels between them.
        const sizes = new ResizeObserver(() => {
            document.documentElement.style.setProperty('--top-h', $('topbar').offsetHeight + 'px');
            document.documentElement.style.setProperty('--bar-h', $('bar').offsetHeight + 'px');
            if (!flight) offset = panelOffset(current);
        });
        sizes.observe($('topbar'));
        sizes.observe($('bar'));
        window.addEventListener('resize', () => { if (!flight) offset = panelOffset(current); });
    }

    // ---------- simulation ----------

    let simRunning = null;      // null: unknown
    let simBusy = false;
    let replayArmed = null;     // timer while Replay waits for a second tap

    function showSim() {
        const known = simRunning !== null && !simBusy;
        for (const button of document.querySelectorAll('[data-sim]')) {
            const name = button.dataset.sim;
            button.disabled = !known || (name === 'start' && simRunning) || (name === 'stop' && !simRunning);
        }
    }

    async function sim(command) {
        const state = !command;
        try {
            const res = await fetch(state ? '/sim' : '/sim/' + command, { method: state ? 'GET' : 'POST', cache: 'no-store' });
            const answer = await res.json();
            if (answer.ok) simRunning = answer.running;
            else if (!answer.busy) {
                simRunning = null;
                if (!state) toast(answer.error);
            }
        } catch {
            simRunning = null;
            if (!state) toast('Could not reach the dashboard server.');
        }
    }

    async function press(button) {
        const command = button.dataset.sim;
        // Replay throws away a running simulation, so then it takes two taps.
        if (command === 'replay' && simRunning && !replayArmed) {
            button.classList.add('confirm');
            button.textContent = 'Tap again to replay';
            replayArmed = setTimeout(disarm, 3000);
            return;
        }
        disarm();
        simBusy = true;
        showSim();
        await sim(command);
        simBusy = false;
        showSim();
    }

    function disarm() {
        clearTimeout(replayArmed);
        replayArmed = null;
        const button = document.querySelector('[data-sim="replay"]');
        button.classList.remove('confirm');
        button.textContent = '↻ Replay';
    }

    // Also follows Start and Stop pressed inside Emulate3D.
    async function pollSim() {
        if (!simBusy) {
            await sim();
            showSim();
        }
        setTimeout(pollSim, 2000);
    }

    // ---------- panels ----------

    const pick = (data, path) => path.split('.').reduce((value, key) => value?.[key], data);

    function setLink(state, text) {
        $('link').dataset.state = state;
        $('link').textContent = text;
    }

    function render() {
        const data = KpiSource.read();
        for (const el of document.querySelectorAll('[data-kpi]')) el.textContent = pick(data, el.dataset.kpi);
        for (const el of document.querySelectorAll('[data-status]')) {
            const status = pick(data, el.dataset.status);
            el.textContent = status.text;
            el.dataset.state = status.state;
        }
        for (const el of document.querySelectorAll('[data-meter]')) {
            const [value, max] = el.dataset.meter.split('/').map(part => isNaN(part) ? pick(data, part) : Number(part));
            el.firstElementChild.style.width = Math.min(100, 100 * value / max) + '%';
        }
        $('clock').textContent = new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }

    function everySecond() {
        KpiSource.tick();
        render();
        Display.apply(viewer, richDisplay); // after a model Reset, and for new boxes
        const idle = (performance.now() - lastTouch) / 1000;
        // Not while editing views: the camera must stay where it is being set up.
        if (moved && idle > IDLE_SECONDS && $('editor').hidden) go(current);
        // Every few seconds, check that Emulate3D still answers.
        if (viewer && ++seconds % 5 === 0) {
            viewerState().then(state => state === 'on' ? setLink('good', 'Live')
                : setLink('critical', state === 'off' ? 'Viewer off' : 'Connection lost'));
        }
    }

    async function main() {
        wire();
        render();
        go('overview');
        setInterval(everySecond, 1000);
        pollSim();
        try { saved = await (await fetch('/views')).json(); } catch { saved = {}; }
        connect();
    }

    main();
})();
