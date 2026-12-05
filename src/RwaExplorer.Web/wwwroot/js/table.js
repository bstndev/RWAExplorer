// RWAExplorer: sortable and filterable tables, vanilla JS.
//
//   <table data-sortable id="tokens">
//     <th data-sort="num">Value</th>               numeric sort (first click: largest first)
//     <th data-sort="text">Name</th>               text sort (first click: A → Z)
//     <td data-value="873200000">$873.2M</td>      raw value used for sorting; empty = missing ("n/a")
//   <input data-filter-for="tokens">               keeps the rows whose text contains the query
//   <span data-count-for="tokens" data-noun="tokens">  item count of the footer, kept in step with the filter
//
// Missing values always stay at the bottom, whatever the direction.
(function () {
  'use strict';

  var EMPTY_ROW_CLASS = 'table-empty';

  function cellValue(row, index) {
    var cell = row.cells[index];
    if (!cell) { return ''; }
    if (cell.hasAttribute('data-value')) { return cell.getAttribute('data-value'); }
    return cell.textContent.trim();
  }

  function dataRows(tbody) {
    var rows = [];
    for (var i = 0; i < tbody.rows.length; i++) {
      if (!tbody.rows[i].classList.contains(EMPTY_ROW_CLASS)) { rows.push(tbody.rows[i]); }
    }
    return rows;
  }

  function compare(a, b, type, direction) {
    if (type === 'num') {
      var x = a === '' ? NaN : parseFloat(a);
      var y = b === '' ? NaN : parseFloat(b);
      var xMissing = isNaN(x);
      var yMissing = isNaN(y);
      if (xMissing && yMissing) { return 0; }
      if (xMissing) { return 1; }
      if (yMissing) { return -1; }
      return (x - y) * direction;
    }
    if (a === '' && b === '') { return 0; }
    if (a === '') { return 1; }
    if (b === '') { return -1; }
    return a.localeCompare(b, 'en', { sensitivity: 'base', numeric: true }) * direction;
  }

  function sortBy(table, header) {
    var headers = header.parentNode.cells;
    var index = Array.prototype.indexOf.call(headers, header);
    var type = header.getAttribute('data-sort');
    var current = header.getAttribute('aria-sort');

    var direction;
    if (current === 'ascending') { direction = -1; }
    else if (current === 'descending') { direction = 1; }
    else { direction = type === 'num' ? -1 : 1; }

    for (var i = 0; i < headers.length; i++) { headers[i].removeAttribute('aria-sort'); }
    header.setAttribute('aria-sort', direction === 1 ? 'ascending' : 'descending');

    var tbody = table.tBodies[0];
    var rows = dataRows(tbody);
    // Stable sort: equal values keep their server order.
    var indexed = rows.map(function (row, position) { return { row: row, position: position }; });
    indexed.sort(function (p, q) {
      var result = compare(cellValue(p.row, index), cellValue(q.row, index), type, direction);
      return result !== 0 ? result : p.position - q.position;
    });
    for (var j = 0; j < indexed.length; j++) { tbody.appendChild(indexed[j].row); }
    var empty = tbody.querySelector('tr.' + EMPTY_ROW_CLASS);
    if (empty) { tbody.appendChild(empty); }
  }

  function emptyRow(table) {
    var tbody = table.tBodies[0];
    var row = tbody.querySelector('tr.' + EMPTY_ROW_CLASS);
    if (!row) {
      row = document.createElement('tr');
      row.className = EMPTY_ROW_CLASS;
      var cell = document.createElement('td');
      cell.colSpan = table.tHead ? table.tHead.rows[0].cells.length : 1;
      cell.textContent = 'No result';
      row.appendChild(cell);
      row.hidden = true;
      tbody.appendChild(row);
    }
    return row;
  }

  function filter(table, query) {
    var needle = query.trim().toLowerCase();
    var rows = dataRows(table.tBodies[0]);
    var visible = 0;
    for (var i = 0; i < rows.length; i++) {
      var match = needle === '' || rows[i].textContent.toLowerCase().indexOf(needle) !== -1;
      rows[i].hidden = !match;
      if (match) { visible++; }
    }
    emptyRow(table).hidden = visible > 0;
    updateCounts(table, needle === '' ? -1 : visible, rows.length);
  }

  // The item count in the footer follows the text filter: "5 of 142 tokens". Without a filter it is the server's text.
  //   <span data-count-for="tokens" data-noun="tokens">142 of 1,203 tokens</span>
  function updateCounts(table, visible, total) {
    var nodes = document.querySelectorAll('[data-count-for="' + table.id + '"]');
    for (var i = 0; i < nodes.length; i++) {
      var node = nodes[i];
      if (!node.hasAttribute('data-original')) { node.setAttribute('data-original', node.textContent); }
      if (visible < 0) {
        node.textContent = node.getAttribute('data-original');
      } else {
        node.textContent = visible + ' of ' + total + ' ' + node.getAttribute('data-noun');
      }
    }
  }

  function init() {
    var tables = document.querySelectorAll('table[data-sortable]');
    for (var i = 0; i < tables.length; i++) {
      (function (table) {
        var headers = table.querySelectorAll('thead th[data-sort]');
        for (var h = 0; h < headers.length; h++) {
          (function (header) {
            header.tabIndex = 0;
            header.addEventListener('click', function () { sortBy(table, header); });
            header.addEventListener('keydown', function (e) {
              if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); sortBy(table, header); }
            });
          })(headers[h]);
        }
      })(tables[i]);
    }

    var inputs = document.querySelectorAll('input[data-filter-for]');
    for (var k = 0; k < inputs.length; k++) {
      (function (input) {
        var table = document.getElementById(input.getAttribute('data-filter-for'));
        if (!table || !table.tBodies.length) { return; }
        input.addEventListener('input', function () { filter(table, input.value); });
      })(inputs[k]);
    }
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
