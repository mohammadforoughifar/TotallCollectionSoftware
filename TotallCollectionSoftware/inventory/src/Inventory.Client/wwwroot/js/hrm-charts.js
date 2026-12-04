/* ============================================================================
   HRM PRO — Commercial Chart.js 4.4.3 Engine + DataGrid Sorting + Button Ripples
   Zero external CDN; uses locally bundled lib/chart.umd.min.js
   ============================================================================ */

(function () {
    'use strict';

    var FONT = "'Vazirmatn', 'IRANSans', Tahoma, 'Segoe UI', sans-serif";

    function fmtFa(v) {
        if (typeof v !== 'number' || isNaN(v)) return String(v || 0);
        return Math.round(v).toLocaleString('fa-IR');
    }

    function fmtShort(v) {
        var abs = Math.abs(v);
        if (abs >= 1e9) return (v / 1e9).toFixed(1).replace(/\.0$/, '') + ' میلیارد';
        if (abs >= 1e6) return (v / 1e6).toFixed(1).replace(/\.0$/, '') + ' میلیون';
        if (abs >= 1e3) return (v / 1e3).toFixed(0) + ' هزار';
        return fmtFa(v);
    }

    // Center KPI plugin for Doughnut charts
    var centerTextPlugin = {
        id: 'hrmCenterText',
        afterDraw: function (chart) {
            var cfg = chart.config.options && chart.config.options._hrmCenter;
            if (!cfg || !cfg.value) return;
            var ctx = chart.ctx;
            var meta = chart.getDatasetMeta(0);
            if (!meta || !meta.data || !meta.data.length) return;
            var x = meta.data[0].x;
            var y = meta.data[0].y;
            ctx.save();
            ctx.textAlign = 'center';
            ctx.textBaseline = 'middle';
            ctx.fillStyle = '#0f172a';
            ctx.font = '800 17px ' + FONT;
            ctx.fillText(cfg.value, x, y - (cfg.title ? 8 : 0));
            if (cfg.title) {
                ctx.fillStyle = '#64748b';
                ctx.font = '600 11px ' + FONT;
                ctx.fillText(cfg.title, x, y + 14);
            }
            ctx.restore();
        }
    };

    window.hrmCharts = {
        _map: {},

        destroy: function (id) {
            if (this._map[id]) {
                try { this._map[id].destroy(); } catch (e) { }
                delete this._map[id];
            }
        },

        renderDonut: function (id, labels, values, colors, centerTitle, centerValue, unit) {
            var el = document.getElementById(id);
            if (!el || !window.Chart) return;
            this.destroy(id);

            var total = (values || []).reduce(function (a, b) { return a + (Number(b) || 0); }, 0);
            var palette = colors && colors.length ? colors : ['#2563eb', '#10b981', '#f59e0b', '#e11d48', '#7c3aed', '#0ea5e9'];

            this._map[id] = new Chart(el, {
                type: 'doughnut',
                data: {
                    labels: labels || [],
                    datasets: [{
                        data: values || [],
                        backgroundColor: palette,
                        borderColor: '#ffffff',
                        borderWidth: 3,
                        borderRadius: 7,
                        hoverOffset: 8
                    }]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    cutout: '70%',
                    animation: { animateScale: true, animateRotate: true, duration: 820, easing: 'easeOutQuart' },
                    _hrmCenter: { title: centerTitle || '', value: centerValue || '' },
                    plugins: {
                        legend: {
                            position: 'bottom',
                            rtl: true,
                            labels: {
                                font: { family: FONT, size: 11.5, weight: '600' },
                                color: '#334155',
                                usePointStyle: true,
                                pointStyle: 'circle',
                                boxWidth: 8,
                                padding: 14
                            }
                        },
                        tooltip: {
                            rtl: true,
                            backgroundColor: 'rgba(15, 23, 42, 0.94)',
                            titleColor: '#f8fafc',
                            bodyColor: '#e2e8f0',
                            borderColor: 'rgba(148, 163, 184, 0.25)',
                            borderWidth: 1,
                            cornerRadius: 10,
                            padding: 11,
                            titleFont: { family: FONT, size: 12, weight: '700' },
                            bodyFont: { family: FONT, size: 12 },
                            callbacks: {
                                label: function (ctx) {
                                    var val = Number(ctx.parsed) || 0;
                                    var pct = total > 0 ? Math.round((val / total) * 1000) / 10 : 0;
                                    var u = unit ? (' ' + unit) : '';
                                    return ' ' + ctx.label + ': ' + fmtFa(val) + u + ' (' + pct + '%)';
                                }
                            }
                        }
                    }
                },
                plugins: [centerTextPlugin]
            });
        },

        renderDoughnut: function (id, labels, values, colors, centerTitle, centerValue, unit) {
            return this.renderDonut(id, labels, values, colors, centerTitle, centerValue, unit);
        },

        renderBar: function (id, labels, datasets, unit, horizontal) {
            var el = document.getElementById(id);
            if (!el || !window.Chart) return;
            this.destroy(id);

            if (Array.isArray(datasets) && datasets.length > 0 && typeof datasets[0] === 'number') {
                var seriesLabel = typeof unit === 'string' ? unit : '';
                var seriesColor = typeof horizontal === 'string' ? horizontal : '#0f766e';
                datasets = [{ label: seriesLabel, data: datasets, color: seriesColor }];
                unit = '';
                horizontal = false;
            }

            var ctx2d = el.getContext('2d');
            var prepared = (datasets || []).map(function (ds, idx) {
                var baseColor = ds.color || (idx === 0 ? '#2563eb' : '#10b981');
                var bg = baseColor;
                if (ctx2d && !Array.isArray(baseColor)) {
                    var grad = horizontal
                        ? ctx2d.createLinearGradient(0, 0, el.clientWidth || 360, 0)
                        : ctx2d.createLinearGradient(0, 0, 0, el.clientHeight || 220);
                    grad.addColorStop(0, baseColor);
                    grad.addColorStop(1, baseColor + 'aa');
                    bg = grad;
                }
                return {
                    label: ds.label || '',
                    data: ds.data || [],
                    backgroundColor: bg,
                    borderRadius: horizontal ? 8 : 9,
                    borderSkipped: false,
                    maxBarThickness: horizontal ? 20 : 28
                };
            });

            var axisVal = {
                beginAtZero: true,
                grid: { color: 'rgba(15, 23, 42, 0.06)', drawBorder: false },
                border: { display: false },
                ticks: {
                    font: { family: FONT, size: 11 },
                    color: '#64748b',
                    callback: function (v) { return fmtShort(Number(v)); }
                }
            };
            var axisCat = {
                grid: { display: false },
                border: { display: false },
                ticks: { font: { family: FONT, size: 11, weight: '600' }, color: '#334155' }
            };

            this._map[id] = new Chart(el, {
                type: 'bar',
                data: { labels: labels || [], datasets: prepared },
                options: {
                    indexAxis: horizontal ? 'y' : 'x',
                    responsive: true,
                    maintainAspectRatio: false,
                    animation: { duration: 760, easing: 'easeOutQuart' },
                    plugins: {
                        legend: {
                            display: prepared.length > 1,
                            position: 'top',
                            align: 'end',
                            rtl: true,
                            labels: {
                                font: { family: FONT, size: 11.5, weight: '600' },
                                color: '#334155',
                                usePointStyle: true,
                                pointStyle: 'circle',
                                boxWidth: 8
                            }
                        },
                        tooltip: {
                            rtl: true,
                            backgroundColor: 'rgba(15, 23, 42, 0.94)',
                            borderColor: 'rgba(148, 163, 184, 0.25)',
                            borderWidth: 1,
                            cornerRadius: 10,
                            padding: 11,
                            titleFont: { family: FONT, size: 12, weight: '700' },
                            bodyFont: { family: FONT, size: 12 },
                            callbacks: {
                                label: function (ctx) {
                                    var val = horizontal ? ctx.parsed.x : ctx.parsed.y;
                                    var u = unit ? (' ' + unit) : '';
                                    var prefix = ctx.dataset.label ? (ctx.dataset.label + ': ') : '';
                                    return ' ' + prefix + fmtFa(val) + u;
                                }
                            }
                        }
                    },
                    scales: horizontal
                        ? { x: axisVal, y: axisCat }
                        : { x: axisCat, y: axisVal }
                }
            });
        }
    };

    // =========================================================================
    // Tactile Button Ripples + Click-to-Sort Commercial DataGrid Enhancement
    // =========================================================================
    function toNumber(txt) {
        var s = (txt || '').replace(/[۰-۹]/g, function (d) { return '۰۱۲۳۴۵۶۷۸۹'.indexOf(d); })
            .replace(/[٬,،\sریالروزساعت%h]/g, '').trim();
        var n = parseFloat(s);
        return isNaN(n) ? null : n;
    }

    function markSortableHeaders() {
        var ths = document.querySelectorAll('.hrm-pro table.table thead th');
        ths.forEach(function (th) {
            if (th.hasAttribute('data-hrm-sort')) return;
            var txt = (th.textContent || '').trim();
            if (!txt || txt === 'عملیات' || txt === '#') return;
            th.setAttribute('data-hrm-sort', 'none');
        });
    }

    // Event delegation: ripple on buttons inside .hrm-pro
    document.addEventListener('pointerdown', function (e) {
        var btn = e.target && e.target.closest ? e.target.closest('.hrm-pro .btn') : null;
        if (!btn || btn.disabled) return;
        var rect = btn.getBoundingClientRect();
        var size = Math.max(rect.width, rect.height);
        var span = document.createElement('span');
        span.className = 'hp-ripple';
        span.style.width = span.style.height = size + 'px';
        span.style.left = (e.clientX - rect.left - size / 2) + 'px';
        span.style.top = (e.clientY - rect.top - size / 2) + 'px';
        btn.appendChild(span);
        setTimeout(function () { if (span.parentNode) span.parentNode.removeChild(span); }, 520);
    }, true);

    // Event delegation: click-to-sort columns in .hrm-pro DataGrids
    document.addEventListener('click', function (e) {
        var th = e.target && e.target.closest ? e.target.closest('.hrm-pro table.table thead th[data-hrm-sort]') : null;
        if (!th) return;
        var table = th.closest('table');
        var tbody = table && table.querySelector('tbody');
        if (!tbody) return;

        var idx = Array.prototype.indexOf.call(th.parentNode.children, th);
        var cur = th.getAttribute('data-hrm-sort');
        var dir = cur === 'asc' ? 'desc' : 'asc';

        Array.prototype.forEach.call(th.parentNode.children, function (c) {
            if (c.hasAttribute('data-hrm-sort')) c.setAttribute('data-hrm-sort', 'none');
        });
        th.setAttribute('data-hrm-sort', dir);

        var rows = Array.prototype.slice.call(tbody.querySelectorAll('tr'));
        rows.sort(function (a, b) {
            var ta = (a.children[idx] ? a.children[idx].textContent : '').trim();
            var tb = (b.children[idx] ? b.children[idx].textContent : '').trim();
            var na = toNumber(ta), nb = toNumber(tb);
            var cmp = (na !== null && nb !== null) ? (na - nb) : ta.localeCompare(tb, 'fa');
            return dir === 'asc' ? cmp : -cmp;
        });
        rows.forEach(function (r) { tbody.appendChild(r); });
    });

    // Periodically mark newly rendered Blazor HRM tables as sortable
    var obs = new MutationObserver(function () { markSortableHeaders(); });
    if (document.body) obs.observe(document.body, { childList: true, subtree: true });
    window.addEventListener('DOMContentLoaded', markSortableHeaders);

    // Bento Executive Pro — 3-Palette Theme Switcher (indigo | emerald | obsidian)
    var THEME_KEY = 'hrm_bento_theme_v1';
    function applyTheme(t) {
        var valid = (t === 'emerald' || t === 'obsidian') ? t : 'indigo';
        document.documentElement.setAttribute('data-hrm-theme', valid);
        try { localStorage.setItem(THEME_KEY, valid); } catch (e) {}
        return valid;
    }
    window.hrmTheme = {
        get: function () {
            try { return localStorage.getItem(THEME_KEY) || 'indigo'; } catch (e) { return 'indigo'; }
        },
        set: function (t) { return applyTheme(t); }
    };
    applyTheme(window.hrmTheme.get());
})();
