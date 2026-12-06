// RWAExplorer: wallet page. Fetches /api/wallet/{address} and renders the RWA exposure. Vanilla JS, no framework.
//
// Where the address comes from decides whether it goes in the URL:
//   typed / pasted / sample  -> /wallet?address=... (shareable link)
//   connected wallet         -> never in the URL (privacy); the page URL is reset to /wallet
// The server validates the address again: the check below only saves a round trip.
(function () {
  'use strict';

  var BASE58_ADDRESS = /^[1-9A-HJ-NP-Za-km-z]{32,44}$/;
  var POOL_SHARE_FLAG = 0.01; // position >= 1% of the token's DEX liquidity
  var TOKEN_SLICES = 5;       // "By token" chart: the largest positions, the rest in one slice

  var configNode = document.getElementById('wallet-config');
  var config = configNode ? JSON.parse(configNode.textContent) : {};
  var samples = config.samples || [];
  var classes = {};
  (config.liquidityClasses || []).forEach(function (c) { classes[c.name] = c; });

  function byId(id) { return document.getElementById(id); }

  var form = byId('wallet-form');
  var input = byId('wallet-address');
  var fieldError = byId('wallet-address-error');
  var sampleButton = byId('wallet-sample');
  var connectBox = byId('wallet-connect');
  var providersBox = byId('wallet-providers');
  var providersNone = byId('wallet-providers-none');
  var connectedBox = byId('wallet-connected');
  var statusBox = byId('wallet-status');
  var emptyBox = byId('wallet-empty');
  var resultBox = byId('wallet-result');

  var state = {
    request: null,       // AbortController of the lookup in flight
    lastLookup: null,    // { address, origin } for "Try again"
    wallet: null,        // connected Wallet Standard wallet
    walletAddress: null, // its public address (kept in memory only)
    unwatch: null,
    charts: [],
    sampleIndex: 0
  };

  // ---------- Formatting (same output as DisplayFormat in C#) ----------

  var usd = RwaCharts.usd;

  function usable(value) {
    return value !== null && value !== undefined && isFinite(value);
  }

  function ratio(fraction) {
    if (!usable(fraction)) { return 'n/a'; }
    var percent = fraction * 100;
    if (percent !== 0 && Math.abs(percent) < 1) { return percent.toFixed(2) + '%'; }
    return percent.toFixed(1) + '%';
  }


  function count(value) {
    return usable(value) ? value.toLocaleString('en-US') : 'n/a';
  }

  function amount(value) {
    if (!usable(value)) { return 'n/a'; }
    var digits = value >= 1000 ? 2 : (value >= 1 ? 4 : 6);
    return value.toLocaleString('en-US', { maximumFractionDigits: digits });
  }

  function assetType(key) {
    if (!key || key === 'unknown') { return 'Other'; }
    var k = key.trim().toLowerCase();
    if (k === 'stock') { return 'Stocks'; }
    if (k === 'etf') { return 'ETFs'; }
    if (k === 'commodity') { return 'Commodities'; }
    return k.charAt(0).toUpperCase() + k.substring(1).replace(/_/g, ' ');
  }

  function shortAddress(address) {
    return address.length > 12 ? address.substring(0, 4) + '…' + address.substring(address.length - 4) : address;
  }

  function plural(n, word) {
    return n + ' ' + word + (n === 1 ? '' : 's');
  }

  // ---------- DOM helpers (textContent only: API strings are never parsed as HTML) ----------

  function el(tag, className, text) {
    var node = document.createElement(tag);
    if (className) { node.className = className; }
    if (text !== undefined && text !== null) { node.textContent = text; }
    return node;
  }

  // className is optional: 'cell-link' for a row's main link, 'link-quiet' for its others, 'btn' for an action.
  function link(href, text, className) {
    var a = el('a', className || null, text);
    a.href = href;
    return a;
  }

  // A string cell that reads "n/a" gets the muted look of a missing value (same as CellCss.Num in C#).
  function cell(row, content, className, sortValue) {
    if (typeof content === 'string' && content === 'n/a') { className = className ? className + ' na' : 'na'; }
    var td = el('td', className);
    if (typeof content === 'string') { td.textContent = content; } else if (content) { td.appendChild(content); }
    if (sortValue !== undefined) { td.setAttribute('data-value', sortValue === null ? '' : String(sortValue)); }
    row.appendChild(td);
    return td;
  }

  function rawNumber(value) {
    return usable(value) ? value : null;
  }

  function twoLines(main, sub) {
    var wrap = el('span');
    wrap.appendChild(main);
    if (sub) { wrap.appendChild(el('span', 'cell-sub', sub)); }
    return wrap;
  }

  // Mobile card labels: table.js copies each column header into data-label (rows rendered here come later).
  function labelCells(table) {
    if (window.RwaTables) { window.RwaTables.label(table); }
  }

  // Rows are rendered after table.js ran: the table goes back to its first page and shows the new rows paged.
  function refreshRows(table) {
    labelCells(table);
    if (window.RwaTables) { window.RwaTables.refresh(table); }
  }

  // ---------- URL ----------

  function urlAddress() {
    var value = new URLSearchParams(window.location.search).get('address');
    return value ? value.trim() : null;
  }

  function setUrl(address, push) {
    var target = address ? '/wallet?address=' + encodeURIComponent(address) : '/wallet';
    if (window.location.pathname + window.location.search === target) { return; }
    try {
      if (push) { history.pushState(null, '', target); } else { history.replaceState(null, '', target); }
    } catch (e) {
      // History API unavailable (e.g. file:// page): the lookup still works, only the link is not updated.
    }
  }

  // ---------- Page states ----------

  function destroyCharts() {
    for (var i = 0; i < state.charts.length; i++) {
      if (state.charts[i]) { state.charts[i].destroy(); }
    }
    state.charts = [];
  }

  function clearResult() {
    destroyCharts();
    resultBox.hidden = true;
    emptyBox.hidden = true;
    resultBox.removeAttribute('aria-busy');
  }

  function setFieldError(message) {
    fieldError.textContent = message || '';
    fieldError.hidden = !message;
    if (message) { input.setAttribute('aria-invalid', 'true'); } else { input.removeAttribute('aria-invalid'); }
  }

  function showStatus(kind, title, text, actions) {
    statusBox.textContent = '';
    if (!kind) { return; }
    // Same look as the banners of the design system: loading (accent), warning, error.
    var box = el('div', kind === 'loading' ? 'banner' : 'banner banner--' + kind);
    if (kind === 'loading') { box.appendChild(el('span', 'spinner')); }
    var body = el('div');
    body.appendChild(el('strong', null, title));
    if (text) { body.appendChild(el('p', 'banner__text', text)); }
    if (actions && actions.length) {
      var row = el('p', 'actions');
      for (var i = 0; i < actions.length; i++) { row.appendChild(actions[i]); }
      body.appendChild(row);
    }
    box.appendChild(body);
    statusBox.appendChild(box);
  }

  function retryButton() {
    var button = el('button', 'btn', 'Try again');
    button.type = 'button';
    button.addEventListener('click', function () {
      if (state.lastLookup) { lookup(state.lastLookup.address, state.lastLookup.origin); }
    });
    return button;
  }

  function showError(status, body) {
    clearResult();
    var code = body && body.error;
    if (status === 400 || code === 'invalid_address') {
      showStatus(null);
      setFieldError('This is not a valid Solana wallet address.');
      return;
    }
    if (code === 'plan_restricted') {
      showStatus('warning', 'Live wallet lookup is unavailable on this deployment',
        'Reading wallet balances needs a paid CoinGecko API plan, which this server does not use. '
        + 'The market, RWA, issuer and token pages work as usual from the stored data.',
        [link('/rwas', 'Browse RWAs', 'btn'), link('/tokens', 'Browse tokens', 'btn')]);
      return;
    }
    if (status === 429 || code === 'rate_limited') {
      showStatus('warning', 'Too many lookups',
        'This server allows a few wallet lookups per minute from the same connection. Please wait a minute and try again.',
        [retryButton()]);
      return;
    }
    if (status === 0 || status === 502|| status === 504 || code === 'upstream_error') {
      showStatus('error', 'The market data provider did not answer',
        'The wallet balances could not be read right now. Please try again in a moment.', [retryButton()]);
      return;
    }
    showStatus('error', 'Something went wrong',
      'The wallet could not be analyzed (HTTP ' + status + ').', [retryButton()]);
  }

  // ---------- Lookup ----------

  // origin: 'typed' | 'sample' | 'url' | 'connected'
  function lookup(address, origin) {
    address = (address || '').trim();
    setFieldError(null);
    if (!BASE58_ADDRESS.test(address)) {
      clearResult();
      showStatus(null);
      setFieldError(address === ''
        ? 'Enter a Solana wallet address.'
        : 'This is not a valid Solana address: 32 to 44 base58 characters (no 0, O, I or l).');
      return;
    }

    if (origin === 'typed' || origin === 'sample') { setUrl(address, true); }
    if (origin === 'connected') { setUrl(null, false); }
    state.lastLookup = { address: address, origin: origin === 'connected' ? 'connected' : 'url' };

    if (state.request) { state.request.abort(); }
    var controller = new AbortController();
    state.request = controller;

    clearResult();
    resultBox.setAttribute('aria-busy', 'true');
    showStatus('loading', 'Reading the wallet balances…', null);

    fetch('/api/wallet/' + encodeURIComponent(address), {
      headers: { Accept: 'application/json' },
      cache: 'no-store',
      signal: controller.signal
    }).then(function (response) {
      return response.json().catch(function () { return null; }).then(function (body) {
        return { status: response.status, body: body };
      });
    }).then(function (result) {
      if (state.request !== controller) { return; }
      state.request = null;
      if (result.status === 200 && result.body) {
        showStatus(null);
        render(result.body);
      } else {
        showError(result.status, result.body);
      }
    }).catch(function (error) {
      if (error && error.name === 'AbortError') { return; }
      if (state.request !== controller) { return; }
      state.request = null;
      showError(0, null);
    });
  }

  // ---------- Rendering ----------

  // Same markup as the _KpiTile partial.
  function kpi(label, value, hint) {
    var tile = el('div', 'kpi');
    tile.appendChild(el('span', 'kpi__label', label));
    tile.appendChild(el('span', value === 'n/a' ? 'kpi__value num na' : 'kpi__value num', value));
    if (hint) { tile.appendChild(el('span', 'kpi__sub', hint)); }
    return tile;
  }

  // Same markup as the _LiquidityBadge partial.
  function badge(className) {
    var info = classes[className] || classes.NoData || { label: 'No data', cssClass: 'nodata', definition: '' };
    var span = el('span', 'chip chip--' + info.cssClass, info.label);
    span.title = info.definition;
    return span;
  }

  // Liquidity reality check of the wallet: RWA value by liquidity class, as a bar and a two-column legend.
  var CLASS_ORDER = ['Tradable', 'Thin', 'Illiquid', 'NoData'];

  function realityCheck(positions) {
    var totals = {};
    var sum = 0;
    positions.forEach(function (p) {
      if (usable(p.valueUsd) && p.valueUsd > 0) {
        totals[p.liquidityClass] = (totals[p.liquidityClass] || 0) + p.valueUsd;
        sum += p.valueUsd;
      }
    });

    var tile = el('div', 'kpi kpi--wide');
    var head = el('div', 'kpi__head');
    head.appendChild(el('span', 'kpi__label', 'Liquidity reality check'));
    var more = link('/about#liquidity', 'Methodology', 'link-quiet');
    head.appendChild(more);
    tile.appendChild(head);

    var bar = el('div', 'classbar');
    bar.setAttribute('role', 'img');
    var legend = el('ul', 'class-legend class-legend--values');
    CLASS_ORDER.forEach(function (name) {
      var value = totals[name] || 0;
      if (value > 0 && sum > 0) {
        var seg = el('span', 'classbar__seg classbar__seg--' + (classes[name] ? classes[name].cssClass : 'nodata'));
        seg.style.width = (100 * value / sum) + '%';
        bar.appendChild(seg);
      }
      var item = el('li');
      item.appendChild(badge(name));
      item.appendChild(el('span', 'num', usd(value)));
      legend.appendChild(item);
    });
    tile.appendChild(bar);
    tile.appendChild(legend);
    return tile;
  }

  function donut(containerId, labels, values, colors) {
    var box = byId(containerId);
    box.textContent = '';
    box.style.height = '';
    var canvas = el('canvas');
    canvas.setAttribute('role', 'img');
    box.appendChild(canvas);
    var opts = { emptyMessage: 'No position with a known value' };
    if (colors) { opts.colors = colors; }
    state.charts.push(RwaCharts.donut(canvas, labels, values, opts));
  }

  // Positions come sorted by value, largest first: the first ones with a value are the largest.
  function byToken(positions) {
    var valued = positions.filter(function (p) { return usable(p.valueUsd) && p.valueUsd > 0; });
    var labels = [];
    var values = [];
    var colors = [];
    var shown = valued.length > TOKEN_SLICES + 1 ? TOKEN_SLICES : valued.length;
    for (var i = 0; i < shown; i++) {
      labels.push(valued[i].symbol ? valued[i].symbol.toUpperCase() : shortAddress(valued[i].mint));
      values.push(valued[i].valueUsd);
      colors.push('--chart-' + (i + 1));
    }
    if (valued.length > shown) {
      var rest = 0;
      for (var j = shown; j < valued.length; j++) { rest += valued[j].valueUsd; }
      labels.push(plural(valued.length - shown, 'other token'));
      values.push(rest);
      colors.push('--chart-other');
    }
    donut('wallet-by-token', labels, values, colors);
  }

  function renderKpis(data) {
    var box = byId('wallet-kpis');
    box.textContent = '';
    var valueHint = null;
    if (data.positionsWithoutValue > 0) {
      valueHint = plural(data.positionsWithoutValue, 'position') + ' without a known value, left out';
    }
    box.appendChild(kpi('RWA value', usd(data.rwaValueUsd), valueHint));

    var shareHint = null;
    if (usable(data.walletValueUsd)) {
      shareHint = 'of ' + usd(data.walletValueUsd) + ' in known token values';
    }
    box.appendChild(kpi('Wallet share in RWAs', ratio(data.rwaShare), shareHint));
    box.appendChild(realityCheck(data.positions || []));
  }

  // Rows arrive largest value first: the Value column shows it as the active sort.
  function markValueSorted(table) {
    var headers = table.tHead.rows[0].cells;
    for (var h = 0; h < headers.length; h++) { headers[h].removeAttribute('aria-sort'); }
    headers[table.id === 'wallet-positions' ? 4 : 3].setAttribute('aria-sort', 'descending');
  }

  function renderPositions(positions, rwaValue) {
    var table = byId('wallet-positions');
    markValueSorted(table);
    var tbody = table.tBodies[0];
    tbody.textContent = '';

    positions.forEach(function (p) {
      var row = el('tr');

      var tokenLabel = p.symbol ? p.symbol.toUpperCase() : shortAddress(p.mint);
      cell(row, twoLines(link('/token/' + encodeURIComponent(p.mint), tokenLabel, 'cell-link'), p.name), null, tokenLabel);

      var rwaLabel = p.rwaName || p.rwaId;
      cell(row, twoLines(link('/rwa/' + encodeURIComponent(p.rwaId), rwaLabel, 'link-quiet'), assetType(p.assetType)), null, rwaLabel);

      if (p.issuerId) {
        var issuerLabel = p.issuerName || p.issuerId;
        cell(row, link('/issuer/' + encodeURIComponent(p.issuerId), issuerLabel, 'link-quiet'), null, issuerLabel);
      } else {
        cell(row, 'n/a', null, '');
      }

      cell(row, amount(p.amount), 'is-num', rawNumber(p.amount));

      var value = el('span', usable(p.valueUsd) ? null : 'na', usd(p.valueUsd));
      if (p.valueSource === 'WalletApi') {
        var mark = el('span', 'wallet-mark', '*');
        mark.title = 'No CoinGecko reference price for this token: value reported with the wallet balance.';
        value.appendChild(mark);
      }
      cell(row, value, 'is-num', rawNumber(p.valueUsd));

      // A position that weighs in the pools it would be sold into is flagged under the liquidity; a small one is not.
      var liquidity = el('span', usable(p.liquidityUsd) ? null : 'na', usd(p.liquidityUsd));
      var liquidityCell = liquidity;
      if (usable(p.poolLiquidityShare) && p.poolLiquidityShare >= POOL_SHARE_FLAG) {
        var flag = el('span', 'cell-sub is-warn', 'position = ' + ratio(p.poolLiquidityShare));
        flag.title = 'Position value ÷ DEX liquidity of the token on Solana: the larger it is, the more a sale would move the price.';
        liquidityCell = el('span');
        liquidityCell.appendChild(liquidity);
        liquidityCell.appendChild(flag);
      }
      cell(row, liquidityCell, 'is-num', rawNumber(p.liquidityUsd));

      var info = classes[p.liquidityClass];
      cell(row, badge(p.liquidityClass), null, info ? info.label : '');

      tbody.appendChild(row);
    });
    setCount('wallet-positions-count', positions.length, 'position');
    var rwaTitle = 'RWA positions (' + count(positions.length) + ')';
    if (usable(rwaValue)) { rwaTitle += ' · ' + usd(rwaValue); }
    byId('h-positions').textContent = rwaTitle;
    refreshRows(table);
  }

  // The footer count is the full text; table.js shows "1–10 of N" over it when the table is paged.
  function setCount(id, n, noun) {
    var node = byId(id);
    node.textContent = count(n) + ' ' + noun + (n === 1 ? '' : 's');
    node.removeAttribute('data-original');
  }

  function renderOthers(others) {
    var details = byId('wallet-others');
    if (!others || !others.count) {
      details.hidden = true;
      return;
    }
    details.hidden = false;
    details.open = false;

    var summary = 'Other tokens (' + count(others.count) + ')';
    if (usable(others.valueUsd)) { summary += ' · ' + usd(others.valueUsd); }
    byId('wallet-others-summary').textContent = summary;
    markValueSorted(byId('wallet-others-table'));

    var tbody = byId('wallet-others-table').tBodies[0];
    tbody.textContent = '';
    (others.top || []).forEach(function (t) {
      var row = el('tr');
      cell(row, twoLines(el('span', null, t.symbol ? t.symbol.toUpperCase() : '?'), t.name), null, t.symbol || '');
      var mint = el('code', 'addr', shortAddress(t.mint));
      mint.title = t.mint;
      cell(row, mint);
      cell(row, amount(t.amount), 'is-num', rawNumber(t.amount));
      cell(row, usd(t.valueUsd), 'is-num', rawNumber(t.valueUsd));
      tbody.appendChild(row);
    });
    setCount('wallet-others-count', (others.top || []).length, 'token');
    refreshRows(byId('wallet-others-table'));

    // Tokens left out: those worth less than $1 or without a known value, then those past the largest ones listed.
    var small = others.smallCount || 0;
    var beyond = Math.max(0, (others.count || 0) - small - (others.top || []).length);
    var notes = [];
    if (small > 0) {
      notes.push(plural(small, 'token') + ' worth less than $1 or without a known value ' + (small === 1 ? 'is' : 'are') + ' hidden');
    }
    if (beyond > 0) { notes.push(plural(beyond, 'more token') + ' not listed'); }
    byId('wallet-others-more').textContent = notes.join(' · ');
  }

  function render(data) {
    resultBox.removeAttribute('aria-busy');
    byId('wallet-truncated').hidden = !data.balancesTruncated;

    var positions = data.positions || [];
    if (!positions.length) {
      var others = (data.otherTokens && data.otherTokens.count) || 0;
      var text = others > 0
        ? 'This wallet holds ' + plural(others, 'token') + ', none of them a known Solana RWA.'
        : 'This wallet holds no token we could read.';
      if (data.balancesTruncated) { text += ' Only its first balances were read.'; }
      byId('wallet-empty-text').textContent = text;
      emptyBox.hidden = false;
      return;
    }

    resultBox.hidden = false;
    renderKpis(data);
    byToken(positions);
    donut('wallet-by-type',
      data.byAssetType.map(function (g) { return assetType(g.key); }),
      data.byAssetType.map(function (g) { return g.valueUsd; }));
    donut('wallet-by-issuer',
      data.byIssuer.map(function (g) { return g.key === 'unknown' ? 'Unknown issuer' : (g.name || g.key); }),
      data.byIssuer.map(function (g) { return g.valueUsd; }));
    renderPositions(positions, data.rwaValueUsd);
    renderOthers(data.otherTokens);
  }

  // ---------- Connected wallet (Wallet Standard) ----------

  function renderProviders(wallets) {
    providersBox.textContent = '';
    wallets.forEach(function (wallet) {
      var button = el('button', 'btn wallet-provider');
      button.type = 'button';
      var src = RwaWalletStandard.icon(wallet);
      if (src) {
        var img = el('img', 'wallet-icon');
        img.src = src;
        img.alt = '';
        img.width = 20;
        img.height = 20;
        button.appendChild(img);
      }
      button.appendChild(document.createTextNode(wallet.name));
      button.addEventListener('click', function () { connect(wallet); });
      providersBox.appendChild(button);
    });
    providersNone.hidden = wallets.length > 0;
  }

  function showConnected(wallet, address) {
    var src = RwaWalletStandard.icon(wallet);
    var icon = byId('wallet-connected-icon');
    icon.hidden = !src;
    if (src) { icon.src = src; }
    byId('wallet-connected-name').textContent = wallet.name;
    var code = byId('wallet-connected-address');
    code.textContent = shortAddress(address);
    code.title = address;
    connectedBox.hidden = false;
    connectBox.hidden = true;
  }

  function forgetWallet() {
    if (state.unwatch) { state.unwatch(); }
    state.unwatch = null;
    state.wallet = null;
    state.walletAddress = null;
    connectedBox.hidden = true;
    connectBox.hidden = false;
  }

  function connect(wallet) {
    setFieldError(null);
    showStatus('loading', 'Waiting for ' + wallet.name + '…', 'Approve the connection in the wallet. Only the public address is shared.');
    RwaWalletStandard.connect(wallet).then(function (address) {
      onConnected(wallet, address);
    }, function () {
      showStatus('warning', 'Not connected', wallet.name + ' did not share an address (request cancelled or refused).');
    });
  }

  function onConnected(wallet, address) {
    forgetWallet();
    state.wallet = wallet;
    state.walletAddress = address;
    // Account switched or wallet locked in the extension: follow it.
    state.unwatch = RwaWalletStandard.watch(wallet, function (next) {
      if (state.wallet !== wallet || next === state.walletAddress) { return; }
      if (!next) {
        forgetWallet();
        clearResult();
        showStatus(null);
        return;
      }
      state.walletAddress = next;
      showConnected(wallet, next);
      lookup(next, 'connected');
    });
    input.value = '';
    showConnected(wallet, address);
    lookup(address, 'connected');
  }

  function disconnect() {
    var wallet = state.wallet;
    forgetWallet();
    if (wallet) { RwaWalletStandard.disconnect(wallet); }
    if (state.request) { state.request.abort(); state.request = null; }
    state.lastLookup = null;
    clearResult();
    showStatus(null);
  }

  // ---------- Events ----------

  form.addEventListener('submit', function (event) {
    event.preventDefault();
    if (state.wallet) { disconnect(); }
    lookup(input.value, 'typed');
  });

  input.addEventListener('input', function () { setFieldError(null); });

  if (sampleButton && samples.length) {
    sampleButton.addEventListener('click', function () {
      if (state.wallet) { disconnect(); }
      var address = samples[state.sampleIndex % samples.length];
      state.sampleIndex++;
      input.value = address;
      lookup(address, 'sample');
    });
  }

  byId('wallet-disconnect').addEventListener('click', disconnect);

  // Back / forward between looked-up addresses.
  window.addEventListener('popstate', function () {
    if (state.wallet) { return; }
    var address = urlAddress();
    input.value = address || '';
    if (address) {
      lookup(address, 'url');
    } else {
      if (state.request) { state.request.abort(); state.request = null; }
      clearResult();
      showStatus(null);
      setFieldError(null);
    }
  });

  // ---------- Start ----------

  connectBox.hidden = false;
  RwaWalletStandard.onChange(renderProviders);

  var initial = urlAddress();
  if (initial) {
    input.value = initial;
    lookup(initial, 'url');
  }
})();
