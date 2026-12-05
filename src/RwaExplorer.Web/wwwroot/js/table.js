// RWAExplorer: sortable and filterable tables, vanilla JS.
//
//   <table data-sortable id="tokens">
//     <th data-sort="num">Value</th>               numeric sort (first click: largest first)
//     <th data-sort="text">Name</th>               text sort (first click: A → Z)
//     <td data-value="873200000">$873.2M</td>      raw value used for sorting; empty = missing ("n/a")
//   <input data-filter-for="tokens">               keeps the rows whose text contains the query
//   <span data-count-for="tokens" data-noun="tokens">  item count of the footer, kept in step with the filter
//   <th data-sort="num" data-sort-default>       the table starts sorted on this column (numbers: largest first)
//   <table data-paginate>                       shows 25 rows at a time (25 / 50 / 100 / All), the choice lasts while the page is open
//   <table data-paginate data-page-sizes="10,25,50,100,0" data-page-default="10">   its own choices and default
//   <table class="data">                         every cell gets its column header as data-label (cards on phones, see site.css)
//
// A sortable header gets a <button class="th-btn">: it is announced as a button and works with the keyboard.
// Missing values always stay at the bottom, whatever the direction.
// Sorting and filtering always work on every row of the table, not only on the page shown; without JS all rows show.
(function () {
  'use strict';

  var EMPTY_ROW_CLASS = 'table-empty';
  var PAGE_SIZES = [25, 50, 100, 0];   // 0 = all rows: the default choices, a table may set its own (data-page-sizes)
  var DEFAULT_PAGE_SIZE = 25;          // a table may set its own default (data-page-default)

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

    view(table).page = 1;
    render(table);
  }

  // Per-table state: the text filter, the page shown and its size (0 = all rows).
  function view(table) {
    if (!table._view) { table._view = { query: '', page: 1, size: 0, pager: null }; }
    return table._view;
  }

  // data-page-sizes="10,25,50,100,0" and data-page-default="10" override the defaults of this table.
  function pageSizesOf(table) {
    var attr = table.getAttribute('data-page-sizes');
    if (!attr) { return PAGE_SIZES; }
    return attr.split(',').map(function (s) { return parseInt(s, 10); });
  }

  function pageDefaultOf(table) {
    var size = parseInt(table.getAttribute('data-page-default'), 10);
    return pageSizesOf(table).indexOf(size) !== -1 ? size : DEFAULT_PAGE_SIZE;
  }


  function count(n) { return n.toLocaleString('en-US'); }

  // Applies the text filter and the page to the rows: a row shows when it matches and sits on the current page.
  function render(table) {
    var v = view(table);
    var tbody = table.tBodies[0];
    var rows = dataRows(tbody);
    var matching = [];
    for (var i = 0; i < rows.length; i++) {
      if (rows[i]._filtered) { rows[i].hidden = true; } else { matching.push(rows[i]); }
    }

    var pages = v.size > 0 ? Math.max(1, Math.ceil(matching.length / v.size)) : 1;
    if (v.page > pages) { v.page = pages; }
    var from = v.size > 0 ? (v.page - 1) * v.size : 0;
    var to = v.size > 0 ? Math.min(from + v.size, matching.length) : matching.length;
    for (var j = 0; j < matching.length; j++) { matching[j].hidden = j < from || j >= to; }

    var empty = matching.length === 0 ? emptyRow(table) : tbody.querySelector('tr.' + EMPTY_ROW_CLASS);
    if (empty) { empty.hidden = matching.length > 0; }

    updatePager(table, pages);
    updateCounts(table, matching.length, rows.length, from, to, v.query !== '');
  }

  function buildPager(table) {
    var v = view(table);
    var nav = document.createElement('nav');
    nav.className = 'pager';
    nav.setAttribute('aria-label', 'Pagination');
    nav.hidden = true;

    var label = document.createElement('label');
    label.className = 'pager__size';
    label.appendChild(document.createTextNode('Rows per page '));
    var select = document.createElement('select');
    select.className = 'input';
    var sizes = pageSizesOf(table);
    for (var i = 0; i < sizes.length; i++) {
      var option = document.createElement('option');
      option.value = String(sizes[i]);
      option.textContent = sizes[i] === 0 ? 'All' : String(sizes[i]);
      option.selected = sizes[i] === v.size;
      select.appendChild(option);
    }
    label.appendChild(select);
    select.addEventListener('change', function () {
      v.size = parseInt(select.value, 10);
      v.page = 1;
      render(table);
    });

    var previous = pagerButton('Previous', 'Previous page');
    var next = pagerButton('Next', 'Next page');
    var status = document.createElement('span');
    status.className = 'pager__status';
    status.setAttribute('aria-live', 'polite');
    previous.addEventListener('click', function () { goTo(table, v.page - 1); });
    next.addEventListener('click', function () { goTo(table, v.page + 1); });

    nav.appendChild(label);
    nav.appendChild(previous);
    nav.appendChild(status);
    nav.appendChild(next);
    var wrap = table.parentNode;
    wrap.parentNode.insertBefore(nav, wrap.nextSibling);
    v.pager = { nav: nav, previous: previous, next: next, status: status };
  }

  function pagerButton(text, label) {
    var button = document.createElement('button');
    button.type = 'button';
    button.className = 'btn btn--small';
    button.textContent = text;
    button.setAttribute('aria-label', label);
    return button;
  }

  function goTo(table, page) {
    view(table).page = page;
    render(table);
    // The pager sits under the rows: bring the top of the table back into view when it scrolled away.
    var wrap = table.parentNode;
    if (wrap.getBoundingClientRect().top < 0) { wrap.scrollIntoView(); }
  }

  // The pager is always shown on a paginated table, even when everything fits on one page (the page size stays visible).
  function updatePager(table, pages) {
    var pager = view(table).pager;
    if (!pager) { return; }
    var v = view(table);
    pager.nav.hidden = false;
    var paged = v.size > 0;
    pager.previous.hidden = !paged;
    pager.next.hidden = !paged;
    pager.status.hidden = !paged;
    pager.previous.disabled = v.page <= 1;
    pager.next.disabled = v.page >= pages;
    pager.status.textContent = 'Page ' + count(v.page) + ' of ' + count(pages);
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
    for (var i = 0; i < rows.length; i++) {
      rows[i]._filtered = needle !== '' && rows[i].textContent.toLowerCase().indexOf(needle) === -1;
    }
    var v = view(table);
    v.query = needle;
    v.page = 1;
    render(table);
  }

  // The item count in the footer follows the text filter and the page: "5 of 142 tokens", "51–100 of 142 tokens".
  // With neither, it is the server's text.
  //   <span data-count-for="tokens" data-noun="tokens">142 of 1,203 tokens</span>
  function updateCounts(table, matching, total, from, to, filtered) {
    var nodes = document.querySelectorAll('[data-count-for="' + table.id + '"]');
    var paged = to - from < matching;
    for (var i = 0; i < nodes.length; i++) {
      var node = nodes[i];
      if (!node.hasAttribute('data-original')) { node.setAttribute('data-original', node.textContent); }
      var noun = node.getAttribute('data-noun');
      if (paged) {
        node.textContent = count(from + 1) + '–' + count(to) + ' of ' + count(matching) + ' ' + noun;
      } else if (filtered) {
        node.textContent = count(matching) + ' of ' + count(total) + ' ' + noun;
      } else {
        node.textContent = node.getAttribute('data-original');
      }
    }
  }

  // Copies each column header into the data-label of its cells (read by the phone layout of site.css).
  function labelCells(table) {
    if (!table.tHead || !table.tHead.rows.length) { return; }
    var headers = table.tHead.rows[0].cells;
    var labels = [];
    for (var i = 0; i < headers.length; i++) { labels.push(headers[i].textContent.trim()); }
    for (var b = 0; b < table.tBodies.length; b++) {
      var rows = table.tBodies[b].rows;
      for (var r = 0; r < rows.length; r++) {
        for (var c = 0; c < rows[r].cells.length && c < labels.length; c++) {
          var cell = rows[r].cells[c];
          if (!cell.hasAttribute('data-label')) { cell.setAttribute('data-label', labels[c]); }
        }
      }
    }
  }

  // Moves the header's content into a button, so sorting is a real button for the keyboard and screen readers.
  function sortButton(table, header) {
    var button = document.createElement('button');
    button.type = 'button';
    button.className = 'th-btn';
    while (header.firstChild) { button.appendChild(header.firstChild); }
    header.appendChild(button);
    button.addEventListener('click', function () { sortBy(table, header); });
  }

  function init() {
    var dataTables = document.querySelectorAll('table.data');
    for (var d = 0; d < dataTables.length; d++) { labelCells(dataTables[d]); }

    var paginated = document.querySelectorAll('table[data-paginate]');
    for (var p = 0; p < paginated.length; p++) {
      if (paginated[p].tBodies.length) {
        view(paginated[p]).size = pageDefaultOf(paginated[p]);
        buildPager(paginated[p]);
        render(paginated[p]);
      }
    }

    var tables = document.querySelectorAll('table[data-sortable]');
    for (var i = 0; i < tables.length; i++) {
      (function (table) {
        var headers = table.querySelectorAll('thead th[data-sort]');
        for (var h = 0; h < headers.length; h++) {
          sortButton(table, headers[h]);
        }
        var initial = table.querySelector('thead th[data-sort-default]');
        if (initial) { sortBy(table, initial); }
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

  // Back to the first page, then the page is applied to the rows (for tables whose rows are rendered later).
  function refreshRows(table) {
    view(table).page = 1;
    render(table);
  }

  // Goes to the page that holds the row (a link to a row further down a paginated table).
  function revealRow(row) {
    var table = row.closest('table');
    if (!table || !table._view || table._view.size === 0) { return; }
    var rows = dataRows(table.tBodies[0]);
    var position = -1;
    var shown = 0;
    for (var i = 0; i < rows.length; i++) {
      if (rows[i]._filtered) { continue; }
      if (rows[i] === row) { position = shown; }
      shown++;
    }
    if (position === -1) { return; }
    table._view.page = Math.floor(position / table._view.size) + 1;
    render(table);
  }

  // For tables whose rows are rendered later (wallet.js), and for links to a row (matrix.js).
  window.RwaTables = { label: labelCells, refresh: refreshRows, reveal: revealRow };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
