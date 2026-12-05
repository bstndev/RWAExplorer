// RWAExplorer: token, RWA and issuer pages. Vanilla JS; charts need charts.js (and Chart.js) loaded first.
//
//   <form data-autosubmit>                         submits as soon as a <select> changes (filters in the query string)
//   <div data-range-for="ID"> <button data-days>   period buttons of the history charts in #ID
//   <div id="ID"> <div class="chart" data-series="KEY" data-format="usd">
//   <script type="application/json" id="ID-data">  { KEY: [{ label, points: [{ x: ms, y }] }] }
(function () {
  'use strict';

  var DAY_MS = 24 * 60 * 60 * 1000;

  function autosubmit() {
    var forms = document.querySelectorAll('form[data-autosubmit]');
    for (var i = 0; i < forms.length; i++) {
      (function (form) {
        // Drop-downs, check boxes and radios submit as soon as they change.
        form.addEventListener('change', function (e) {
          if (e.target.matches('select, input[type="checkbox"], input[type="radio"]')) { form.submit(); }
        });
        // The text search filters live; Enter also puts it in the address.
        var search = form.querySelector('input[type="search"]');
        if (search) {
          search.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') { e.preventDefault(); form.submit(); }
          });
        }
      })(forms[i]);
    }
  }

  // Check-box drop-downs: close on outside click or Escape.
  function multiSelects() {
    var boxes = document.querySelectorAll('details[data-multi]');
    if (!boxes.length) { return; }
    document.addEventListener('click', function (e) {
      for (var i = 0; i < boxes.length; i++) {
        if (boxes[i].open && !boxes[i].contains(e.target)) { boxes[i].open = false; }
      }
    });
    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') { return; }
      for (var i = 0; i < boxes.length; i++) { boxes[i].open = false; }
    });
  }

  // The period ends at the latest stored point, not at "now": an old database still shows its last days.
  function lastTime(data) {
    var last = -Infinity;
    for (var key in data) {
      if (!Object.prototype.hasOwnProperty.call(data, key)) { continue; }
      var series = data[key];
      for (var i = 0; i < series.length; i++) {
        var points = series[i].points || [];
        for (var j = 0; j < points.length; j++) { last = Math.max(last, points[j].x); }
      }
    }
    return last;
  }

  function slice(series, from) {
    return series.map(function (s) {
      return { label: s.label, points: (s.points || []).filter(function (p) { return p.x >= from; }) };
    });
  }

  // Most real points in any one series.
  function pointCount(series) {
    var most = 0;
    for (var i = 0; i < series.length; i++) {
      var points = series[i].points || [];
      var n = 0;
      for (var j = 0; j < points.length; j++) { if (points[j].y !== null) { n++; } }
      most = Math.max(most, n);
    }
    return most;
  }

  // A line needs two snapshots: with one, say so instead of drawing an empty axis.
  function notEnough(box) {
    if (box._chart) { box._chart.destroy(); box._chart = null; }
    box.innerHTML = '';
    var p = document.createElement('p');
    p.className = 'state-panel';
    p.textContent = 'Not enough history yet: the chart starts with the second market sync.';
    box.appendChild(p);
    box.style.height = 'auto';
  }

  function render(box, series, format) {
    if (box._chart) { box._chart.destroy(); box._chart = null; }
    box.innerHTML = '';
    box.style.height = '';
    var canvas = document.createElement('canvas');
    box.appendChild(canvas);
    if (typeof RwaCharts === 'undefined') { return; }
    box._chart = RwaCharts.line(canvas, series, { format: format, emptyMessage: 'No data for this period' });
  }

  function historyCharts() {
    var groups = document.querySelectorAll('[data-range-for]');
    for (var i = 0; i < groups.length; i++) {
      (function (group) {
        var id = group.getAttribute('data-range-for');
        var target = document.getElementById(id);
        var json = document.getElementById(id + '-data');
        if (!target || !json) { return; }
        var data = JSON.parse(json.textContent);
        var end = lastTime(data);
        var boxes = target.querySelectorAll('.chart[data-series]');
        var buttons = group.querySelectorAll('button[data-days]');

        function show(days) {
          var from = isFinite(end) ? end - days * DAY_MS : -Infinity;
          for (var b = 0; b < boxes.length; b++) {
            var key = boxes[b].getAttribute('data-series');
            if (pointCount(data[key] || []) < 2) { notEnough(boxes[b]); continue; }
            render(boxes[b], slice(data[key] || [], from), boxes[b].getAttribute('data-format') || 'usd');
          }
          for (var k = 0; k < buttons.length; k++) {
            buttons[k].setAttribute('aria-pressed', buttons[k].getAttribute('data-days') === String(days) ? 'true' : 'false');
          }
        }

        for (var k = 0; k < buttons.length; k++) {
          buttons[k].addEventListener('click', function (e) {
            show(parseInt(e.currentTarget.getAttribute('data-days'), 10));
          });
        }

        var pressed = group.querySelector('button[aria-pressed="true"]');
        show(pressed ? parseInt(pressed.getAttribute('data-days'), 10) : 30);
      })(groups[i]);
    }
  }

  function init() {
    autosubmit();
    multiSelects();
    historyCharts();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
