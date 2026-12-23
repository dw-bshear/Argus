(() => {
  document.querySelectorAll('[data-auto-open="true"]').forEach(form => {
    form.querySelector('select[name="view"]')?.addEventListener('change', () => form.requestSubmit());
  });
  const colors = new Set(['blue', 'green', 'yellow', 'red', 'purple', 'black', 'white', 'gray']);
  document.querySelectorAll('[data-banner-form]').forEach(form => {
    const preview = form.querySelector('[data-banner-preview]');
    if (!preview) return;
    const update = () => {
      const inherited = form.querySelector('[data-banner-mode]')?.value === 'inherit';
      const enabled = inherited ? form.dataset.defaultEnabled === 'true' : form.querySelector('[name="enabled"]').checked;
      const background = inherited ? form.dataset.defaultBackground : form.querySelector('[name="background"]').value;
      const foreground = inherited ? form.dataset.defaultForeground : form.querySelector('[name="foreground"]').value;
      const text = inherited ? form.dataset.defaultText : form.querySelector('[name="bannerText"]').value;
      preview.className = `banner-preview view-banner bg-${colors.has(background) ? background : 'blue'} fg-${colors.has(foreground) ? foreground : 'white'}`;
      preview.textContent = enabled ? (text || 'Banner text') : 'Banner disabled';
    };
    form.addEventListener('input', update);
    form.addEventListener('change', update);
    update();
  });
  document.querySelectorAll('[data-location-form]').forEach(form => {
    const allLocations = form.querySelector('[name="allLocations"]');
    const picker = form.querySelector('[data-location-picker]');
    if (!allLocations || !picker) return;
    const update = () => {
      picker.hidden = allLocations.checked;
      allLocations.setAttribute('aria-expanded', String(!allLocations.checked));
    };
    allLocations.addEventListener('change', update);
    update();
  });
})();
