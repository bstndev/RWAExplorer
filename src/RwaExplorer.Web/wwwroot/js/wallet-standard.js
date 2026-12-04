// RWAExplorer: minimal Wallet Standard client (https://github.com/wallet-standard/wallet-standard), vanilla JS.
//
// Discovery protocol, as implemented by Phantom, Solflare, Backpack and other Solana wallets:
//   - a wallet loaded AFTER the page dispatches "wallet-standard:register-wallet" on window, with a callback in
//     event.detail; the page calls it with an API object { register(...wallets) };
//   - a wallet loaded BEFORE the page listens for "wallet-standard:app-ready"; the page dispatches it once,
//     with the same API object in event.detail.
//
// Read-only on purpose: the only wallet feature used to get data is "standard:connect", which returns the public
// accounts. No signing feature (solana:signMessage, solana:signTransaction…) is ever called.
var RwaWalletStandard = (function () {
  'use strict';

  var CONNECT = 'standard:connect';
  var DISCONNECT = 'standard:disconnect';
  var EVENTS = 'standard:events';

  // Known wallets are listed first, in this order; any other Solana wallet follows.
  var PREFERRED = ['Phantom', 'Solflare', 'Backpack'];

  var registered = [];
  var listeners = [];

  function notify() {
    var current = list();
    for (var i = 0; i < listeners.length; i++) {
      try { listeners[i](current); } catch (e) { console.error(e); }
    }
  }

  function register() {
    var added = [];
    for (var i = 0; i < arguments.length; i++) {
      var wallet = arguments[i];
      if (wallet && registered.indexOf(wallet) === -1) {
        registered.push(wallet);
        added.push(wallet);
      }
    }
    if (added.length) { notify(); }
    return function unregister() {
      for (var j = 0; j < added.length; j++) {
        var index = registered.indexOf(added[j]);
        if (index !== -1) { registered.splice(index, 1); }
      }
      notify();
    };
  }

  var api = Object.freeze({ register: register });

  function isSolanaWallet(wallet) {
    if (!wallet || typeof wallet.name !== 'string' || !wallet.features || !wallet.features[CONNECT]) { return false; }
    var chains = wallet.chains || [];
    for (var i = 0; i < chains.length; i++) {
      if (typeof chains[i] === 'string' && chains[i].indexOf('solana:') === 0) { return true; }
    }
    return false;
  }

  function rank(name) {
    var index = PREFERRED.indexOf(name);
    return index === -1 ? PREFERRED.length : index;
  }

  // Solana wallets able to connect, one per name (some extensions register the same wallet twice).
  function list() {
    var byName = {};
    var result = [];
    for (var i = 0; i < registered.length; i++) {
      var wallet = registered[i];
      if (isSolanaWallet(wallet) && !byName[wallet.name]) {
        byName[wallet.name] = true;
        result.push(wallet);
      }
    }
    result.sort(function (a, b) { return rank(a.name) - rank(b.name) || a.name.localeCompare(b.name); });
    return result;
  }

  // Calls fn(wallets) now and on every registration change.
  function onChange(fn) {
    listeners.push(fn);
    fn(list());
  }

  // Icon as a data: image URI (the standard requires one); null otherwise, so nothing is loaded from elsewhere.
  function icon(wallet) {
    var value = wallet && wallet.icon;
    if (typeof value === 'string' && /^data:image\/(svg\+xml|png|webp|gif|jpeg);/.test(value)) { return value; }
    return null;
  }

  // Address of the first Solana account; prefers a mainnet account.
  function addressOf(accounts) {
    if (!accounts || !accounts.length) { return null; }
    for (var i = 0; i < accounts.length; i++) {
      var chains = accounts[i].chains || [];
      if (chains.indexOf('solana:mainnet') !== -1 && typeof accounts[i].address === 'string') {
        return accounts[i].address;
      }
    }
    return typeof accounts[0].address === 'string' ? accounts[0].address : null;
  }

  // Resolves with the public address (base58) of the account the user approved.
  function connect(wallet) {
    return Promise.resolve(wallet.features[CONNECT].connect()).then(function (output) {
      var accounts = (output && output.accounts) || wallet.accounts;
      var address = addressOf(accounts);
      if (!address) { throw new Error('The wallet returned no account.'); }
      return address;
    });
  }

  function disconnect(wallet) {
    var feature = wallet && wallet.features && wallet.features[DISCONNECT];
    if (!feature) { return Promise.resolve(); }
    return Promise.resolve(feature.disconnect()).catch(function () { /* already disconnected */ });
  }

  // Calls fn(address or null) when the wallet's accounts change (account switch, lock, disconnect from the wallet).
  // Returns a function that stops watching.
  function watch(wallet, fn) {
    var feature = wallet && wallet.features && wallet.features[EVENTS];
    if (!feature || typeof feature.on !== 'function') { return function () { }; }
    var off = feature.on('change', function (properties) {
      if (properties && properties.accounts) { fn(addressOf(properties.accounts)); }
    });
    return typeof off === 'function' ? off : function () { };
  }

  // Wallets loaded after this script.
  window.addEventListener('wallet-standard:register-wallet', function (event) {
    try {
      if (typeof event.detail === 'function') { event.detail(api); }
    } catch (e) {
      console.error(e);
    }
  });

  // Wallets loaded before this script.
  try {
    window.dispatchEvent(new CustomEvent('wallet-standard:app-ready', { detail: api }));
  } catch (e) {
    console.error(e);
  }

  return { onChange: onChange, list: list, icon: icon, connect: connect, disconnect: disconnect, watch: watch };
})();
