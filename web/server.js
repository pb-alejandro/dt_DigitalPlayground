// Front for the Emulate3D WebGL viewer, used by the factory dashboard test.
//
//   node web/server.js      then open http://localhost:8080
//
// Emulate3D's port 9080 also hosts the MCP server, which can edit the model and run code.
// The browser therefore never talks to 9080: this server passes on only the scene data and
// mesh/texture files. Query strings are dropped (/Model.dat?Reset=True would reset the
// model), except the viewer's own session id.
//
// The page can also start, pause and replay the simulation (e3d-control.ps1 presses Emulate3D's
// own buttons). That is fine while only this computer is served; think again before opening
// this server to the network, because everyone who reaches it could then press them.
'use strict';

const http = require('http');
const fs = require('fs');
const path = require('path');
const readline = require('readline');
const { spawn } = require('child_process');

const PORT = Number(process.env.PORT || 8080);
const E3D_PORT = Number(process.env.E3D_PORT || 9080);
const E3D_WEBROOT = process.env.E3D_WEBROOT || 'C:\\Program Files (x86)\\Emulate3D 2026\\WebRoot';

const PUBLIC_DIR = path.join(__dirname, 'public');
const VIEWS_FILE = path.join(__dirname, 'views.json');
const VIEW_NAMES = ['overview', 'production', 'warehouse'];
const HOSTS = [`localhost:${PORT}`, `127.0.0.1:${PORT}`];

const TYPES = {
    '.html': 'text/html; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.map': 'application/json; charset=utf-8'
};
const PAGES = {
    '/': 'index.html',
    '/index.html': 'index.html',
    '/dashboard.css': 'dashboard.css',
    '/dashboard.js': 'dashboard.js',
    '/dummy-kpi.js': 'dummy-kpi.js',
    '/display.js': 'display.js'
};
// Everything that may be fetched from Emulate3D.
const SCENE_FILE = /^\/Model\.dat$|^\/[^?]+\.(dat|png|jpe?g|gif|bmp|dds|tga)$/i;

const agent = new http.Agent({ keepAlive: true, maxSockets: 8 });
const refused = new Set();

function send(res, status, body, type) {
    res.writeHead(status, { 'content-type': type || 'text/plain; charset=utf-8', 'cache-control': 'no-store' });
    res.end(body);
}

function sendFile(res, file) {
    fs.readFile(file, (err, data) => {
        if (err) return send(res, 404, 'Not found');
        send(res, 200, data, TYPES[path.extname(file).toLowerCase()] || 'application/octet-stream');
    });
}

function readViews() {
    try { return JSON.parse(fs.readFileSync(VIEWS_FILE, 'utf8')); } catch { return {}; }
}

function writeViews(views) {
    const tmp = VIEWS_FILE + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(views, null, 2) + '\n');
    fs.renameSync(tmp, VIEWS_FILE);
}

const isPoint = p => Array.isArray(p) && p.length === 3 && p.every(Number.isFinite);

// POST /views/<name> saves a camera position, DELETE /views/<name> goes back to the default.
function changeView(req, res, name) {
    const origin = req.headers.origin;
    if (origin && !HOSTS.some(h => origin === `http://${h}`)) return send(res, 403, 'Wrong origin');
    if (!VIEW_NAMES.includes(name)) return send(res, 404, 'Unknown view');

    if (req.method === 'DELETE') {
        const views = readViews();
        delete views[name];
        writeViews(views);
        return send(res, 200, JSON.stringify(views), TYPES['.map']);
    }

    if (!String(req.headers['content-type']).startsWith('application/json')) return send(res, 415, 'JSON only');
    let body = '';
    req.on('data', chunk => {
        body += chunk;
        if (body.length > 2000) req.destroy();
    });
    req.on('end', () => {
        let view;
        try { view = JSON.parse(body); } catch { return send(res, 400, 'Bad JSON'); }
        if (!view || !isPoint(view.position) || !isPoint(view.target)) return send(res, 400, 'Need position and target');
        const views = readViews();
        views[name] = { position: view.position, target: view.target };
        writeViews(views);
        send(res, 200, JSON.stringify(views), TYPES['.map']);
    });
}

// One PowerShell helper stays running; it handles one command at a time.
let helper = null, waiting = null;

function control(command) {
    if (waiting) return Promise.resolve({ ok: false, busy: true, error: 'Still working on the last command.' });
    if (!helper) {
        helper = spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', path.join(__dirname, 'e3d-control.ps1')], { stdio: ['pipe', 'pipe', 'inherit'] });
        const gone = () => { helper = null; waiting?.({ ok: false, error: 'The control helper stopped.' }); };
        helper.on('exit', gone);
        helper.on('error', gone);
        readline.createInterface({ input: helper.stdout }).on('line', line => {
            try { waiting?.(JSON.parse(line)); } catch { console.log(line); }
        });
    }
    return new Promise(resolve => {
        const timer = setTimeout(() => helper?.kill(), 20000);
        waiting = answer => { clearTimeout(timer); waiting = null; resolve(answer); };
        helper.stdin.write(command + '\n');
    });
}

async function simulation(res, command) {
    const answer = await control(command);
    send(res, answer.ok ? 200 : answer.busy ? 409 : 502, JSON.stringify(answer), TYPES['.map']);
}

function forward(req, res, pathname) {
    const headers = {};
    if (req.headers['session-id']) headers['Session-Id'] = req.headers['session-id'];

    const upstream = http.get({ host: 'localhost', port: E3D_PORT, path: pathname, headers, agent, timeout: 15000 }, up => {
        // On a server error, drop the connection so the viewer retries instead of parsing junk.
        if (up.statusCode >= 500) { up.resume(); return res.destroy(); }
        const out = { 'cache-control': 'no-store' };
        for (const key of ['content-type', 'content-length', 'content-encoding']) {
            if (up.headers[key]) out[key] = up.headers[key];
        }
        res.writeHead(up.statusCode, out);
        up.pipe(res);
    });
    upstream.on('timeout', () => upstream.destroy(new Error('timeout')));
    upstream.on('error', () => res.destroy());
}

// Is Emulate3D serving the viewer? Asks for its start page, which costs no viewer session.
function status(res) {
    const reply = viewer => send(res, 200, JSON.stringify({ viewer }), TYPES['.map']);
    http.get({ host: 'localhost', port: E3D_PORT, path: '/', timeout: 4000 }, up => {
        up.resume();
        reply(up.statusCode === 200 ? 'on' : 'off');
    })
        .on('timeout', function () { this.destroy(new Error('timeout')); })
        .on('error', () => reply('unreachable'));
}

function refuse(req, res, status) {
    const what = `${req.method} ${req.url.split('?')[0]}`;
    if (!refused.has(what)) {
        refused.add(what);
        console.log(`refused: ${what}`);
    }
    send(res, status, 'Refused');
}

const server = http.createServer((req, res) => {
    // Only answer to our own address (stops other web sites from reaching us through DNS tricks).
    if (!HOSTS.includes(req.headers.host)) return refuse(req, res, 403);

    let url, pathname, decoded;
    try {
        url = new URL(req.url, 'http://localhost');
        pathname = url.pathname; // without the query string
        decoded = decodeURIComponent(pathname);
    } catch {
        return refuse(req, res, 400);
    }
    if (decoded.includes('..') || decoded.includes('\\') || decoded.startsWith('//')) return refuse(req, res, 400);

    const view = /^\/views\/([a-z]+)$/.exec(pathname);
    if (view && (req.method === 'POST' || req.method === 'DELETE')) return changeView(req, res, view[1]);
    // Only our own page may press the buttons, so the Origin header is required here.
    const command = /^\/sim\/(start|stop|replay)$/.exec(pathname);
    if (command && req.method === 'POST') {
        if (!HOSTS.some(h => req.headers.origin === `http://${h}`)) return refuse(req, res, 403);
        return simulation(res, command[1]);
    }
    if (req.method !== 'GET') return refuse(req, res, 405);
    if (pathname === '/sim') return simulation(res, 'state');

    if (pathname === '/views') return send(res, 200, JSON.stringify(readViews()), TYPES['.map']);
    if (PAGES[pathname]) return sendFile(res, path.join(PUBLIC_DIR, PAGES[pathname]));
    // The viewer's own scripts come straight from the Emulate3D install (not copied into the repo).
    if (/^\/js\/.+\.(js|map|css)$/.test(decoded)) return sendFile(res, path.join(E3D_WEBROOT, decoded));
    if (pathname === '/status') return status(res);
    if (SCENE_FILE.test(decoded) && !decoded.startsWith('/js/')) {
        // The viewer says which session it is; without it Emulate3D resends the whole model.
        const session = url.searchParams.get('Session');
        const keep = pathname === '/Model.dat' && session && /^[0-9a-f-]{32,40}$/i.test(session);
        return forward(req, res, keep ? `${pathname}?Session=${session}` : pathname);
    }

    refuse(req, res, 404);
});

server.listen(PORT, '127.0.0.1', () => {
    console.log(`Factory dashboard: http://localhost:${PORT}  (this computer only)`);
    if (!fs.existsSync(path.join(E3D_WEBROOT, 'js', 'Viewer.js'))) {
        console.log(`Warning: viewer scripts not found in ${E3D_WEBROOT} (set E3D_WEBROOT).`);
    }
});
