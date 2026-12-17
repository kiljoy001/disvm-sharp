(function () {
  'use strict';

  function decode(base64) {
    const binary = atob(base64);
    const out = new Uint8ClampedArray(binary.length);
    for (let i = 0; i < binary.length; i++) out[i] = binary.charCodeAt(i);
    return out;
  }

  window.draw9demo = {
    band(id, base64, x, y, w, h, fullWidth, fullHeight) {
      const canvas = document.getElementById(id);
      if (!canvas) return;
      if (canvas.width !== fullWidth) canvas.width = fullWidth;
      if (canvas.height !== fullHeight) canvas.height = fullHeight;
      const ctx = canvas.getContext('2d');
      if (!ctx || w <= 0 || h <= 0) return;
      const rgba = decode(base64);
      ctx.putImageData(new ImageData(rgba, w, h), x, y);
    },

    mapPoint(id, clientX, clientY) {
      const canvas = document.getElementById(id);
      if (!canvas) return [0, 0];
      const rect = canvas.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return [0, 0];
      return [
        Math.floor((clientX - rect.left) * canvas.width / rect.width),
        Math.floor((clientY - rect.top) * canvas.height / rect.height),
      ];
    },
  };
})();
