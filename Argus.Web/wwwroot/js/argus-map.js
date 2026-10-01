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

  const map = L.map(mapElement, {
    minZoom,
    maxZoom,
    maxBounds: [[-85, -180], [85, 180]],
    maxBoundsViscosity: 0.75,
    worldCopyJump: false
  }).setView([defaultLatitude, defaultLongitude], initialZoom);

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
  tiles.addTo(map);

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
    .then((feed) => {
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
        map.fitBounds(clusterGroup.getBounds(), { padding: [28, 28], maxZoom: initialZoom });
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
