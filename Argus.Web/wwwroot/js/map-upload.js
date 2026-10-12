(() => {
  document.querySelectorAll('form[data-upload-limit]').forEach((form) => {
    const input = form.querySelector('input[type=file]');
    const limit = Number(form.dataset.uploadLimit);
    const validate = () => {
      const oversized = input.files && Array.from(input.files).some((file) => file.size > limit);
      input.setCustomValidity(oversized ? `Archive exceeds the ${Math.floor(limit / 1024 / 1024)} MiB upload limit. Extract a smaller region or ask an administrator to raise the server limit.` : '');
      return !oversized;
    };
    input.addEventListener('change', validate);
    form.addEventListener('submit', (event) => {
      if (!validate()) { event.preventDefault(); input.reportValidity(); }
    });
  });
})();
