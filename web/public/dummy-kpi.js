// Made-up numbers that move a little, so the panels look alive.
// Real data later replaces only this file: keep the shape that read() returns.
(function () {
    'use strict';

    const state = {
        stock: 24, stored: 61, retrieved: 37,
        lines: [
            { processed: 19, busy: 82, onPallet: 7, palletsDone: 1, phase: 3 },
            { processed: 17, busy: 74, onPallet: 5, palletsDone: 1, phase: 11 }
        ],
        truckClock: 0, shipUsed: 2, seconds: 0
    };

    // [duration in s, status text, status state, pallets on the trailer, next arrival shown]
    const TRUCK = [
        [25, 'Reversing in', 'good', 6],
        [40, 'Unloading', 'good', 4],
        [30, 'Loading', 'good', 2],
        [20, 'Leaving', 'good', 6],
        [45, 'Away', 'idle', 0]
    ];
    const CYCLE = TRUCK.reduce((sum, phase) => sum + phase[0], 0);

    const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
    const mmss = s => Math.floor(s / 60) + ':' + String(Math.floor(s % 60)).padStart(2, '0');

    function truck() {
        let t = state.truckClock % CYCLE;
        for (const [duration, text, kind, onTrailer] of TRUCK) {
            if (t < duration) {
                return { text, state: kind, onTrailer, next: mmss(CYCLE - (state.truckClock % CYCLE)) };
            }
            t -= duration;
        }
    }

    function tick() {
        state.seconds++;
        state.truckClock++;
        for (const line of state.lines) {
            line.phase++;
            if (line.phase % 20 === 0) {
                line.processed++;
                line.onPallet++;
                if (line.onPallet > 12) {
                    line.onPallet = 1;
                    line.palletsDone++;
                    state.shipUsed = state.shipUsed % 6 + 1;
                }
                line.busy = clamp(line.busy + Math.round(Math.random() * 6 - 3), 55, 96);
            }
        }
        if (state.seconds % 7 === 0 && state.stock < 58) { state.stock++; state.stored++; }
        if (state.seconds % 11 === 0 && state.stock > 6) { state.stock--; state.retrieved++; }
    }

    function read() {
        const processed = state.lines[0].processed + state.lines[1].processed;
        return {
            overview: {
                processed,
                perHour: 340 + Math.round(12 * Math.sin(state.seconds / 17)),
                palletsDone: state.lines[0].palletsDone + state.lines[1].palletsDone
            },
            lines: state.lines.map(line => {
                const processing = line.phase % 20 < 16;
                return {
                    processed: line.processed, busy: line.busy, onPallet: line.onPallet,
                    text: processing ? 'Processing' : 'Waiting for box',
                    state: processing ? 'good' : 'warning'
                };
            }),
            warehouse: {
                stock: state.stock, capacity: 60, stored: state.stored,
                retrieved: state.retrieved, shipUsed: state.shipUsed
            },
            crane: state.seconds % 14 < 7
                ? { text: 'Storing', state: 'good' }
                : { text: 'Retrieving', state: 'good' },
            truck: truck()
        };
    }

    window.KpiSource = { read, tick };
})();
