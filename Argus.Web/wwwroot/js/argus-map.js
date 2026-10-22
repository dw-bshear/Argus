(() => {
  const mapElement = document.getElementById('argus-map');
  if (!mapElement || typeof L === 'undefined') {
    return;
  }

  const initialZoom = Number(mapElement.dataset.initialZoom || 3);
  const minZoom = Number(mapElement.dataset.minZoom || 3);
  const maxZoom = Number(mapElement.dataset.maxZoom || 8);
  const defaultLatitude = Number(mapElement.dataset.defaultLatitude || 20);
  const defaultLongitude = Number(mapElement.dataset.defaultLongitude || 0);
  const tileUrl = mapElement.dataset.tileUrl || '/map-tiles/{z}/{x}/{y}.png';
  const locationsUrl = mapElement.dataset.mapLocationsUrl || '/api/map/locations';
  const warning = document.getElementById('map-tile-warning');

  let sourceMinZoom = minZoom;
  let sourceMaxZoom = maxZoom;
  // Leaflet's world is 256 * 2^zoom CSS pixels wide (also for the GL bridge).
  // Adapt to the viewport, not an arbitrary fixed zoom that fails on wide screens.
  const viewportMinZoom = () => Math.min(sourceMaxZoom,
    Math.max(sourceMinZoom, Math.ceil(Math.log2(Math.max(256, mapElement.clientWidth || 256) / 256))));
  const map = L.map(mapElement, {
    minZoom: viewportMinZoom(),
    maxZoom,
    maxBounds: [[-85, -180], [85, 180]],
    maxBoundsViscosity: 0.75,
    worldCopyJump: false
  }).setView([defaultLatitude, defaultLongitude], Math.max(initialZoom, viewportMinZoom()));
  map.on('resize', () => map.setMinZoom(viewportMinZoom()));

  function setZoomRange(minimum, maximum) {
    sourceMinZoom = minimum;
    sourceMaxZoom = maximum;
    map.setMaxZoom(maximum);
    map.setMinZoom(viewportMinZoom());
  }

  const tiles = L.tileLayer(tileUrl, {
    minZoom,
    maxZoom,
    noWrap: true,
    attribution: 'Offline map tiles'
  });

  tiles.on('tileerror', () => {
    if (warning) {
      warning.hidden = false;
    }
  });
  // Keep business markers independent from the optional basemap.
  const basemapReady = configureBasemap();

  async function configureBasemap() {
    let layer;
    let usingZip = false;
    const useZip = () => {
      if (usingZip) return;
      // Retire only the basemap, once, even when archive and renderer errors race.
      usingZip = true;
      mapElement.dataset.activeSource = 'zip';
      mapElement.dataset.vectorReady = 'false';
      if (layer) { map.removeLayer(layer); layer = undefined; }
      setZoomRange(minZoom, maxZoom);
      map.setMaxBounds([[-85, -180], [85, 180]]);
      tiles.addTo(map);
    };
    const failBasemap = () => {
      if (warning) warning.hidden = false;
      useZip();
    };
    try {
      const response = await fetch('/api/map/source', { headers: { Accept: 'application/json' } });
      if (!response.ok) throw new Error('Unable to load map source');
      const source = await response.json();
      if (!source) { useZip(); return; }
      const archiveUrl = new URL(`/map-data/${source.id}.pmtiles`, location.origin).href;
      const archive = new pmtiles.PMTiles(archiveUrl);
      await archive.getHeader();
      const originalGetZxy = archive.getZxy.bind(archive);
      // The official raster adapter hides absent tiles; surface missing coverage
      // and fall back to ZIP on archive/network errors without losing markers.
      archive.getZxy = async (...args) => {
        try {
          const tile = await originalGetZxy(...args);
          if (!tile && warning) warning.hidden = false;
          return tile;
        } catch (error) {
          if (error.name === 'AbortError') throw error;
          failBasemap();
          return undefined;
        }
      };
      setZoomRange(source.minZoom, source.maxZoom);
      const bounds = [[Math.max(-85, source.south), source.west], [Math.min(85, source.north), source.east]];
      map.setMaxBounds(bounds);
      map.fitBounds(bounds, { maxZoom: source.maxZoom });
      if (source.tileType === 'MVT') {
        const styleResponse = await fetch('/lib/protomaps/style.json');
        if (!styleResponse.ok) throw new Error('Offline vector style is unavailable');
        const style = await styleResponse.json();
        // Inline styles have no base URL for MapLibre's sprite resolver.
        style.sprite = new URL('/lib/protomaps/sprites/light', location.origin).href;
        style.glyphs = `${location.origin}/lib/protomaps/fonts/{fontstack}/{range}.pbf`;
        // Never consume URLs/styles from uploaded metadata. All style resources
        // are fixed local assets; the only source is the authenticated archive.
        const protocol = new pmtiles.Protocol();
        protocol.add(archive);
        maplibregl.addProtocol('pmtiles', protocol.tile);
        style.sources = { protomaps: {
          type: 'vector', url: `pmtiles://${archiveUrl}`,
          minzoom: source.minZoom, maxzoom: source.maxZoom,
          attribution: escapeHtml(source.attribution || 'Offline map tiles')
        } };
        layer = L.maplibreGL({ style, interactive: false, renderWorldCopies: false, attribution: escapeHtml(source.attribution),
          transformRequest: (url) => {
            if (url.startsWith('pmtiles://')) return { url };
            const target = new URL(url, location.origin);
            if (target.origin !== location.origin) throw new Error('Non-local map resource refused');
            return { url: target.href, credentials: 'same-origin' };
          }
        });
        layer.addTo(map);
        const vectorMap = layer.getMaplibreMap();
        vectorMap.on('error', failBasemap);
        vectorMap.on('idle', () => { if (!usingZip) mapElement.dataset.vectorReady = 'true'; });
        // Expose the renderer through the element for the offline verification
        // runner (no business data or credentials are exposed).
        mapElement.argusVectorMap = vectorMap;
        mapElement.dataset.activeSource = 'vector-pmtiles';
        return;
      }
      layer = pmtiles.leafletRasterLayer(archive, {
        minZoom: source.minZoom, maxZoom: source.maxZoom, noWrap: true,
        bounds, attribution: escapeHtml(source.attribution || 'Offline map tiles')
      });
      layer.on('tileload', (event) => {
        event.tile.addEventListener('error', () => { if (warning) warning.hidden = false; }, { once: true });
      });
      layer.addTo(map);
      mapElement.dataset.activeSource = 'pmtiles';
    } catch {
      failBasemap();
    }
  }

  const clusterGroup = L.markerClusterGroup({
    showCoverageOnHover: false,
    maxClusterRadius: 42,
    iconCreateFunction: (cluster) => {
      const markers = cluster.getAllChildMarkers();
      const healthStates = markers.map((marker) => marker.options.argusHealth || 'Unknown');
      const health = worstHealth(healthStates).toLowerCase();
      return L.divIcon({
        html: `<span>${cluster.getChildCount()}</span>`,
        className: `argus-cluster argus-cluster-${health}`,
        iconSize: L.point(42, 42)
      });
    }
  });

  fetch(locationsUrl, { headers: { 'Accept': 'application/json' } })
    .then((response) => {
      if (!response.ok) {
        throw new Error(`Map location endpoint returned ${response.status}`);
      }
      return response.json();
    })
    .then(async (feed) => {
      const locations = feed.locations || feed.Locations || [];
      locations.forEach((location) => {
        const health = location.health || location.Health || 'Unknown';
        const marker = L.marker([Number(location.latitude ?? location.Latitude), Number(location.longitude ?? location.Longitude)], {
          argusHealth: health,
          icon: locationIcon(health)
        });
        marker.bindPopup(popupHtml(location));
        clusterGroup.addLayer(marker);
      });

      map.addLayer(clusterGroup);
      if (locations.length > 0) {
        // Source discovery must not overwrite location framing when its request
        // finishes last. Markers themselves remain independent of the basemap.
        await basemapReady;
        map.fitBounds(clusterGroup.getBounds(), { padding: [28, 28], maxZoom: Math.min(maxZoom, sourceMaxZoom) });
      }
    })
    .catch((error) => {
      const message = document.createElement('div');
      message.className = 'map-warning map-warning-floating';
      message.textContent = `Unable to load Argus map locations: ${error.message}`;
      mapElement.appendChild(message);
    });

  function locationIcon(health) {
    const normalized = String(health || 'Unknown').toLowerCase();
    return L.divIcon({
      className: `argus-location-icon argus-location-${normalized}`,
      html: '<span></span>',
      iconSize: [24, 24],
      iconAnchor: [12, 12],
      popupAnchor: [0, -12]
    });
  }

  function popupHtml(location) {
    const name = escapeHtml(location.name ?? location.Name ?? 'Location');
    const health = escapeHtml(String(location.health ?? location.Health ?? 'Unknown'));
    const statusText = escapeHtml(location.statusText ?? location.StatusText ?? 'No status');
    const totalNodes = location.totalNodes ?? location.TotalNodes ?? 0;
    const downNodeNames = location.downNodeNames ?? location.DownNodeNames ?? [];
    const downList = downNodeNames.length > 0
      ? `<p class="popup-label">Down nodes</p><ul>${downNodeNames.map((node) => `<li>${escapeHtml(node)}</li>`).join('')}</ul>`
      : '<p class="popup-ok">No down nodes reported.</p>';

    return `<div class="argus-map-popup">
      <strong>${name}</strong>
      <span class="popup-health popup-${health.toLowerCase()}">${health}</span>
      <p>${statusText}</p>
      <p class="popup-label">Total nodes: ${totalNodes}</p>
      ${downList}
    </div>`;
  }

  function worstHealth(states) {
    if (states.some((state) => String(state).toLowerCase() === 'red')) return 'Red';
    if (states.some((state) => String(state).toLowerCase() === 'yellow')) return 'Yellow';
    if (states.length > 0 && states.every((state) => String(state).toLowerCase() === 'green')) return 'Green';
    return 'Unknown';
  }

  function escapeHtml(value) {
    return String(value).replace(/[&<>'"]/g, (char) => ({
      '&': '&amp;',
      '<': '&lt;',
      '>': '&gt;',
      "'": '&#39;',
      '"': '&quot;'
    }[char]));
  }
})();
