// Run this expression in Chromium after authenticated /Map finishes loading.
// CDP Network recording must additionally cover worker requests, 206 responses
// and failed requests; performance entries alone do not cover workers.
(() => {
  const element = document.getElementById('argus-map');
  const map = element?.argusVectorMap;
  if (!map || element.dataset.activeSource !== 'vector-pmtiles') throw new Error('Vector renderer did not activate');
  if (!map.loaded() || !map.areTilesLoaded()) throw new Error('Vector tiles not loaded');
  const features = map.queryRenderedFeatures();
  if (!features.length) throw new Error('No actual vector features rendered');
  const labels = features.filter(f => map.getLayer(f.layer.id)?.type === 'symbol');
  if (!labels.length) throw new Error('No vector labels rendered');
  const resources = performance.getEntriesByType('resource').map(r => r.name);
  const external = resources.filter(url => /^https?:/.test(url) && new URL(url).origin !== location.origin);
  if (external.length) throw new Error('Upstream resources requested: ' + external.join(','));
  const glyphs = resources.filter(url => url.includes('/lib/protomaps/fonts/') && url.endsWith('.pbf'));
  const sprites = resources.filter(url => url.includes('/lib/protomaps/sprites/'));
  if (!glyphs.length || !sprites.length) throw new Error('Local glyph/sprite chain not exercised');
  const markers = document.querySelectorAll('.argus-location-icon,.argus-cluster');
  if (!markers.length) throw new Error('Argus business markers/clusters missing');
  return { result: 'PASS', renderedFeatures: features.length, renderedLabels: labels.length,
    glyphRequests: glyphs.length, spriteRequests: sprites.length, markerOrClusterCount: markers.length,
    upstreamResources: external, source: element.dataset.activeSource };
})();
