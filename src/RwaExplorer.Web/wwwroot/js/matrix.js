// RWAExplorer: matrix page script, vanilla JS. The matrix reads without it; the filters need it (no Apply button).
//
//   - Cell tooltips that also work with the keyboard (focus) and on touch screens: the first tap on a cell
//     shows its details, a second tap opens the token. Without script, the native title is used.
//   - Filters apply as soon as they change, and blank filters are left out of the shareable URL. The issuer
//     picker applies when it closes, so several issuers can be ticked with a single reload.
//   - A link to a row that the default view does not show ("/matrix#rwa-{id}") opens the full view at that row.
(function () {
  'use strict';

  var tip = null;
  var current = null;
  var lastPointer = 'mouse';
  var tapped = null;

  function ensureTip() {
    if (!tip) {
      tip = document.createElement('div');
      tip.className = 'mx-tip';
      tip.id = 'mx-tip';
      tip.setAttribute('role', 'tooltip');
      tip.hidden = true;
      document.body.appendChild(tip);
    }
    return tip;
  }

  function place(cell) {
    var rect = cell.getBoundingClientRect();
    var box = tip.getBoundingClientRect();
    var margin = 8;
    var left = rect.left + rect.width / 2 - box.width / 2;
    left = Math.max(margin, Math.min(left, window.innerWidth - box.width - margin));
    var top = rect.bottom + 6;
    if (top + box.height > window.innerHeight - margin) {
      top = rect.top - box.height - 6;
    }
    tip.style.left = Math.round(left) + 'px';
    tip.style.top = Math.round(Math.max(margin, top)) + 'px';
  }

  function show(cell) {
    ensureTip();
    if (current && current !== cell) { current.removeAttribute('aria-describedby'); }
    current = cell;
    tip.textContent = cell.getAttribute('data-tip');
    tip.hidden = false;
    cell.setAttribute('aria-describedby', tip.id);
    place(cell);
  }

  function hide() {
    if (tip) { tip.hidden = true; }
    if (current) { current.removeAttribute('aria-describedby'); }
    current = null;
    tapped = null;
  }

  function initTooltips() {
    var cells = document.querySelectorAll('.mx-cell[title]');
    for (var i = 0; i < cells.length; i++) {
      (function (cell) {
        // The custom tooltip replaces the native one, so the details are not shown twice.
        cell.setAttribute('data-tip', cell.getAttribute('title'));
        cell.removeAttribute('title');
        cell.addEventListener('pointerdown', function (e) { lastPointer = e.pointerType || 'mouse'; });
        cell.addEventListener('mouseenter', function () { show(cell); });
        cell.addEventListener('mouseleave', function () { if (lastPointer === 'mouse') { hide(); } });
        cell.addEventListener('focus', function () { show(cell); });
        cell.addEventListener('blur', function () { hide(); });
        cell.addEventListener('click', function (e) {
          // On touch, the first tap shows the details; the second tap (same cell) follows the link.
          if (lastPointer === 'touch' && tapped !== cell) {
            tapped = cell;
            e.preventDefault();
            show(cell);
          }
        });
      })(cells[i]);
    }

    var wrap = document.querySelector('.mx-wrap');
    if (wrap) { wrap.addEventListener('scroll', hide, { passive: true }); }
    window.addEventListener('scroll', hide, { passive: true });
    // Mobile browsers fire resize when their address bar shows or hides: only a width change moves the cells.
    var width = window.innerWidth;
    window.addEventListener('resize', function () {
      if (window.innerWidth !== width) { width = window.innerWidth; hide(); }
    });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') { hide(); } });
    document.addEventListener('pointerdown', function (e) {
      if (current && !current.contains(e.target)) { hide(); }
    });
  }

  function initFilters() {
    var form = document.querySelector('form[data-matrix-filters]');
    if (!form) { return; }

    form.addEventListener('submit', function () {
      // Leave blank filters out of the URL: "/matrix?type=stock" rather than "/matrix?type=stock&issuer=".
      var fields = form.querySelectorAll('select');
      for (var i = 0; i < fields.length; i++) {
        if (fields[i].value === '') { fields[i].disabled = true; }
      }
    });

    // Back/forward cache: the page may come back with the blank filters still disabled.
    window.addEventListener('pageshow', function () {
      var selects = form.querySelectorAll('select');
      for (var i = 0; i < selects.length; i++) { selects[i].disabled = false; }
    });

    function apply() {
      if (typeof form.requestSubmit === 'function') { form.requestSubmit(); } else { form.submit(); }
    }

    // Changes inside a deferred picker wait until it closes.
    var dirty = false;
    var touched = false;
    form.addEventListener('change', function (e) {
      if (e.target.closest('[data-matrix-deferred]')) {
        dirty = true;
        touched = true;
        return;
      }
      apply();
    });

    // The default issuers are ticked but not in the URL: keep them out of it while the picker is untouched,
    // so "/matrix?type=stock" still means "default issuers" and follows the market.
    form.addEventListener('submit', function () {
      if (touched) { return; }
      var defaults = form.querySelector('[data-default-issuers] fieldset');
      if (defaults) { defaults.disabled = true; }
    });
    window.addEventListener('pageshow', function () {
      var fieldsets = form.querySelectorAll('[data-matrix-deferred] fieldset');
      for (var i = 0; i < fieldsets.length; i++) { fieldsets[i].disabled = false; }
    });

    var pickers = form.querySelectorAll('details[data-matrix-deferred]');
    for (var i = 0; i < pickers.length; i++) {
      (function (picker) {
        picker.addEventListener('toggle', function () {
          if (!picker.open && dirty) { dirty = false; apply(); }
        });
        // Close on a click outside or on Escape, like a native drop-down.
        document.addEventListener('pointerdown', function (e) {
          if (picker.open && !picker.contains(e.target)) { picker.open = false; }
        });
        picker.addEventListener('keydown', function (e) {
          if (e.key === 'Escape' && picker.open) {
            picker.open = false;
            picker.querySelector('summary').focus();
          }
        });
      })(pickers[i]);
    }
  }

  // The browser scrolls a targeted row to the top of the matrix, under its sticky header row:
  // bring it just below the header instead, and the matrix just below the top bar.
  function scrollToRow(row) {
    var wrap = row.closest('.mx-wrap');
    if (!wrap) { return; }
    var head = wrap.querySelector('thead');
    var headHeight = head ? head.offsetHeight : 0;
    var offset = row.getBoundingClientRect().top - wrap.getBoundingClientRect().top + wrap.scrollTop;
    wrap.scrollTop = Math.max(0, offset - headHeight - 4);

    var topbar = document.querySelector('.topbar');
    var barHeight = topbar ? topbar.offsetHeight : 0;
    var pageTop = wrap.getBoundingClientRect().top + window.pageYOffset - barHeight - 8;
    window.scrollTo(window.pageXOffset, Math.max(0, pageTop));
  }

  // Links from other pages point at "/matrix#rwa-{id}". When that row is beyond the rows shown by default,
  // reload the full view at the same row.
  function revealTarget() {
    var hash = window.location.hash;
    if (hash.indexOf('#rwa-') !== 0) { return; }
    var row = document.getElementById(decodeURIComponent(hash.substring(1)));
    if (row) {
      hide();
      scrollToRow(row);
      return;
    }
    var wrap = document.querySelector('.mx-wrap[data-show-all-url]');
    if (wrap) { window.location.replace(wrap.getAttribute('data-show-all-url') + hash); }
  }

  function init() {
    initTooltips();
    initFilters();
    revealTarget();
    window.addEventListener('hashchange', revealTarget);
    // The browser's own jump to the fragment can happen after this script: settle the position once loaded.
    window.addEventListener('load', revealTarget);
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
