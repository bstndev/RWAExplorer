// RWAExplorer: Chart.js helpers. Needs ~/lib/chart.js/chart.umd.min.js loaded first.
//
// Rule "no extrapolation": a line only joins points that exist, on a real time axis.
// A gap longer than twice the usual step cuts the line; a missing value is never drawn as 0
// and never interpolated.
var RwaCharts = (function () {
  'use strict';

  function cssVar(name) {
    return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  }

  function palette() {
    return [cssVar('--chart-1'), cssVar('--chart-2'), cssVar('--chart-3'),
      cssVar('--chart-4'), cssVar('--chart-5'), cssVar('--chart-6')];
  }

  // Same output as DisplayFormat.Usd (C#).
  function usd(value) {
    if (value === null || value === undefined || !isFinite(value)) { return 'n/a'; }
    var sign = value < 0 ? '-' : '';
    var abs = Math.abs(value);
    if (abs === 0) { return '$0'; }
    if (abs < 0.01) { return sign + '<$0.01'; }
    if (abs < 1000) { return sign + '$' + abs.toFixed(abs < 100 ? 2 : 0); }
    var suffixes = ['', 'k', 'M', 'B', 'T'];
    var unit = 0;
    var scaled = abs;
    while (unit < suffixes.length - 1 && Math.round(scaled * 10) / 10 >= 1000) {
      scaled = scaled / 1000;
      unit++;
    }
    return sign + '$' + scaled.toFixed(1) + suffixes[unit];
  }

  function percent(value) {
    if (value === null || value === undefined || !isFinite(value)) { return 'n/a'; }
    return value.toFixed(1) + '%';
  }

  var formats = {
    usd: usd,
    pct: percent,
    number: function (v) { return v === null || !isFinite(v) ? 'n/a' : v.toLocaleString('en-US'); }
  };

  var started = false;
  function applyDefaults() {
    if (started || typeof Chart === 'undefined') { return; }
    started = true;
    Chart.defaults.color = cssVar('--chart-axis');
    Chart.defaults.borderColor = cssVar('--chart-grid');
    Chart.defaults.font.family = cssVar('--font-sans');
    Chart.defaults.font.size = 12;
    Chart.defaults.plugins.tooltip.backgroundColor = cssVar('--chart-tooltip-bg');
    Chart.defaults.plugins.tooltip.borderColor = cssVar('--color-border-strong');
    Chart.defaults.plugins.tooltip.borderWidth = 1;
    Chart.defaults.plugins.tooltip.titleColor = cssVar('--color-text-primary');
    Chart.defaults.plugins.tooltip.bodyColor = cssVar('--color-text-primary');
    Chart.defaults.maintainAspectRatio = false;
  }

  function showEmpty(canvas, message) {
    var box = canvas.parentNode;
    var p = document.createElement('p');
    p.className = 'state-panel';
    p.textContent = message || 'No data';
    box.replaceChild(p, canvas);
    box.style.height = 'auto';
  }

  function toTime(x) {
    return typeof x === 'number' ? x : Date.parse(x);
  }

  function median(values) {
    if (!values.length) { return null; }
    var sorted = values.slice().sort(function (a, b) { return a - b; });
    var middle = Math.floor(sorted.length / 2);
    return sorted.length % 2 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
  }

  // Keeps only real points, sorted by time; inserts a null point in every gap longer than 2 × the median
  // step, so the line breaks there instead of joining across missing data. Exposed for tests.
  function withGaps(points) {
    var clean = [];
    for (var i = 0; i < points.length; i++) {
      var t = toTime(points[i].x);
      if (isNaN(t)) { continue; }
      var y = points[i].y;
      clean.push({ x: t, y: (y === null || y === undefined || !isFinite(y)) ? null : y });
    }
    clean.sort(function (a, b) { return a.x - b.x; });

    var steps = [];
    for (var j = 1; j < clean.length; j++) { steps.push(clean[j].x - clean[j - 1].x); }
    var step = median(steps);
    if (!step) { return clean; }

    var result = [clean[0]];
    for (var k = 1; k < clean.length; k++) {
      if (clean[k].x - clean[k - 1].x > 2 * step) {
        result.push({ x: (clean[k].x + clean[k - 1].x) / 2, y: null });
      }
      result.push(clean[k]);
    }
    return result;
  }

  function timeTick(spanMs) {
    var oneDay = 24 * 60 * 60 * 1000;
    var options = spanMs <= 2 * oneDay
      ? { hour: '2-digit', minute: '2-digit', timeZone: 'UTC' }
      : { day: 'numeric', month: 'short', timeZone: 'UTC' };
    var formatter = new Intl.DateTimeFormat('en-GB', options);
    return function (value) { return formatter.format(new Date(value)); };
  }

  // series: [{ label, points: [{ x: ISO string or ms, y: number | null }] }]
  // opts: { format: 'usd' | 'pct' | 'number' }
  function line(canvas, series, opts) {
    applyDefaults();
    opts = opts || {};
    var format = formats[opts.format] || formats.number;
    var colors = palette();

    var min = Infinity;
    var max = -Infinity;
    var datasets = [];
    var hasPoint = false;
    for (var i = 0; i < series.length; i++) {
      var data = withGaps(series[i].points || []);
      for (var j = 0; j < data.length; j++) {
        if (data[j].y !== null) { hasPoint = true; }
        min = Math.min(min, data[j].x);
        max = Math.max(max, data[j].x);
      }
      var color = series[i].color || colors[i % colors.length];
      datasets.push({
        label: series[i].label,
        data: data,
        borderColor: color,
        backgroundColor: color,
        borderWidth: 2,
        pointRadius: data.length > 60 ? 0 : 2,
        pointHoverRadius: 4,
        tension: 0,
        spanGaps: false
      });
    }

    if (!hasPoint) {
      showEmpty(canvas, opts.emptyMessage || 'No data for this period');
      return null;
    }

    return new Chart(canvas, {
      type: 'line',
      data: { datasets: datasets },
      options: {
        parsing: false,
        interaction: { mode: 'nearest', axis: 'x', intersect: false },
        scales: {
          // Linear axis on real timestamps: the spacing between points is the real elapsed time.
          x: { type: 'linear', min: min, max: max, ticks: { callback: timeTick(max - min), maxTicksLimit: 8 }, grid: { display: false } },
          y: { ticks: { callback: function (v) { return format(v); } } }
        },
        plugins: {
          legend: { display: datasets.length > 1 },
          tooltip: {
            callbacks: {
              title: function (items) {
                return items.length ? new Date(items[0].parsed.x).toISOString().replace('T', ' ').substring(0, 16) + ' UTC' : '';
              },
              label: function (item) { return (item.dataset.label ? item.dataset.label + ': ' : '') + format(item.parsed.y); }
            }
          }
        }
      }
    });
  }

  // Values that are missing, not finite or not positive are left out (no slice for them).
  // opts.colors (optional): one CSS variable name per value ('--color-class-tradable'…) instead of the categorical palette.
  function donut(canvas, labels, values, opts) {
    applyDefaults();
    opts = opts || {};
    var format = formats[opts.format] || formats.usd;
    var colors = palette();
    var keptLabels = [];
    var keptValues = [];
    var keptColors = [];
    for (var i = 0; i < values.length; i++) {
      if (values[i] !== null && isFinite(values[i]) && values[i] > 0) {
        keptLabels.push(labels[i]);
        keptValues.push(values[i]);
        if (opts.colors) { keptColors.push(cssVar(opts.colors[i])); }
      }
    }
    if (!keptValues.length) {
      showEmpty(canvas, opts.emptyMessage);
      return null;
    }
    var total = keptValues.reduce(function (a, b) { return a + b; }, 0);
    var sliceColors = opts.colors ? keptColors : keptValues.map(function (_, k) { return k < colors.length ? colors[k] : cssVar('--chart-other'); });

    var chart = new Chart(canvas, {
      type: 'doughnut',
      data: {
        labels: keptLabels,
        datasets: [{ data: keptValues, backgroundColor: sliceColors, borderColor: cssVar('--color-surface'), borderWidth: 2 }]
      },
      options: {
        cutout: '62%',
        plugins: {
          legend: { position: canvas.parentNode.clientWidth < 420 ? 'bottom' : 'right', labels: { boxWidth: 12, padding: 12 } },
          tooltip: {
            callbacks: {
              label: function (item) {
                return item.label + ': ' + format(item.parsed) + ' (' + percent(100 * item.parsed / total) + ')';
              }
            }
          }
        }
      }
    });

    // opts.hidden (optional): labels whose slice starts hidden; a click on the legend shows it again.
    if (opts.hidden) {
      for (var h = 0; h < keptLabels.length; h++) {
        if (opts.hidden.indexOf(keptLabels[h]) >= 0) { chart.toggleDataVisibility(h); }
      }
      chart.update();
    }
    return chart;
  }

  // Horizontal stacked bars: one bar per category, one segment per series (token count).
  // series: [{ label, color (CSS variable name), values: number[] (one per category), hidden?: bool }]
  // opts: { totals: number[] (extra figure per category, shown in the tooltip), totalsLabel: string }
  function stackedBar(canvas, categories, series, opts) {
    applyDefaults();
    opts = opts || {};
    if (!categories.length) {
      showEmpty(canvas, opts.emptyMessage);
      return null;
    }
    var datasets = series.map(function (s) {
      return {
        label: s.label,
        data: s.values,
        backgroundColor: cssVar(s.color),
        borderColor: cssVar('--color-surface'),
        borderWidth: 1,
        hidden: !!s.hidden
      };
    });
    return new Chart(canvas, {
      type: 'bar',
      data: { labels: categories, datasets: datasets },
      options: {
        indexAxis: 'y',
        scales: {
          x: { stacked: true, ticks: { precision: 0 } },
          y: { stacked: true, grid: { display: false } }
        },
        plugins: {
          legend: { position: 'bottom', labels: { boxWidth: 12, padding: 12 } },
          tooltip: {
            callbacks: {
              label: function (item) { return item.dataset.label + ': ' + formats.number(item.parsed.x) + ' tokens'; },
              afterBody: function (items) {
                if (!opts.totals || !items.length) { return ''; }
                return (opts.totalsLabel || 'Total') + ': ' + usd(opts.totals[items[0].dataIndex]);
              }
            }
          }
        }
      }
    });
  }

  return { line: line, donut: donut, stackedBar: stackedBar, withGaps: withGaps, usd: usd };
})();
