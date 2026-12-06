// RWAExplorer: intro page. The YouTube player is loaded only on click, so the page itself contacts no third party.
(function () {
  'use strict';

  var link = document.querySelector('.video[data-youtube-id]');
  if (!link) { return; }

  link.addEventListener('click', function (event) {
    var id = link.getAttribute('data-youtube-id');
    if (!/^[A-Za-z0-9_-]{11}$/.test(id)) { return; }
    event.preventDefault();

    var frame = document.createElement('iframe');
    frame.className = 'video__frame';
    frame.src = 'https://www.youtube-nocookie.com/embed/' + id + '?autoplay=1&rel=0';
    frame.title = 'RWAExplorer demo video';
    frame.allow = 'autoplay; encrypted-media; picture-in-picture; fullscreen';
    frame.allowFullscreen = true;
    link.replaceWith(frame);
    frame.focus();
  });
})();
