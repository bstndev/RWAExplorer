// RWAExplorer: shared page script (loaded on every page).
(function () {
  'use strict';

  // Same thresholds as DataFreshness (C#): past 3 hours, show the date instead of the age.
  var STALE_AFTER_MS = 3 * 60 * 60 * 1000;

  function relative(ageMs) {
    var minutes = Math.floor(ageMs / 60000);
    if (minutes < 1) { return 'just now'; }
    if (minutes < 60) { return minutes + ' min ago'; }
    var hours = Math.floor(minutes / 60);
    if (hours < 24) { return hours + ' h ago'; }
    var days = Math.floor(hours / 24);
    return days === 1 ? '1 day ago' : days + ' days ago';
  }

  // Keep "Updated 12 min ago" current while the page stays open.
  function refreshFreshness() {
    var nodes = document.querySelectorAll('time[data-relative]');
    for (var i = 0; i < nodes.length; i++) {
      var node = nodes[i];
      var at = Date.parse(node.getAttribute('datetime'));
      if (isNaN(at)) { continue; }
      var age = Date.now() - at;
      if (age > STALE_AFTER_MS) {
        node.textContent = 'Data as of ' + node.getAttribute('title');
        node.removeAttribute('data-relative');
        var box = node.closest('.freshness');
        if (box) {
          box.classList.add('freshness--stale');
          var dot = box.querySelector('.dot');
          if (dot) { dot.className = 'dot dot--stale'; }
        }
      } else {
        node.textContent = 'Updated ' + relative(age);
      }
    }
  }

  setInterval(refreshFreshness, 60000);

  // Click-to-copy: <button data-copy="text" data-copied="Mint address copied">. The button turns green
  // (data-state="done") or red ("error") for a moment, and the toast announces the result to screen readers.
  function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      return navigator.clipboard.writeText(text);
    }
    return new Promise(function (resolve, reject) {
      var area = document.createElement('textarea');
      area.value = text;
      area.setAttribute('readonly', '');
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.appendChild(area);
      area.select();
      var ok = false;
      try { ok = document.execCommand('copy'); } catch (e) { ok = false; }
      document.body.removeChild(area);
      if (ok) { resolve(); } else { reject(new Error('copy failed')); }
    });
  }

  var toastTimer = null;
  function toast(message) {
    var box = document.getElementById('toast');
    if (!box) { return; }
    box.textContent = message;
    box.classList.add('is-visible');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { box.classList.remove('is-visible'); }, 2000);
  }

  document.addEventListener('click', function (e) {
    var node = e.target.closest ? e.target.closest('[data-copy]') : null;
    if (!node) { return; }
    function done(state, message) {
      node.setAttribute('data-state', state);
      toast(message);
      setTimeout(function () { node.removeAttribute('data-state'); }, 1800);
    }
    copyText(node.getAttribute('data-copy')).then(function () {
      done('done', node.getAttribute('data-copied') || 'Copied');
    }, function () {
      done('error', 'Copy failed');
    });
  });
})();
