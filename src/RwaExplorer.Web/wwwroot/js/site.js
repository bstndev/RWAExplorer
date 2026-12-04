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
        node.classList.add('freshness-stale');
        node.removeAttribute('data-relative');
      } else {
        node.textContent = 'Updated ' + relative(age);
      }
    }
  }

  setInterval(refreshFreshness, 60000);
})();
