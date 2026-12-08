// DisVM Blazor surface: int[] RGBA bytes -> Uint8ClampedArray -> ImageData.
// No base64. Blazor marshals int[] as a JSON number array (larger than a
// binary byte[] path; 4 numbers per pixel), so present at application frame
// rate, not per VM instruction. Values are 0..255.
window.disvm = {
  present: function (canvas, bytes, width, height) {
    const ctx = canvas.getContext('2d');
    const data = new Uint8ClampedArray(bytes);
    const img = new ImageData(data, width, height);
    ctx.putImageData(img, 0, 0);
  },
  presentCurrent: function (bytes, width, height) {
    const canvas = document.querySelector('.disvm-display');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    ctx.putImageData(new ImageData(new Uint8ClampedArray(bytes), width, height), 0, 0);
  },
  focus: function (canvas) { try { canvas.focus({ preventScroll: true }); } catch (_) { canvas.focus(); } },
  close: function (canvas) { /* nothing to release; component disposal owns state */ }
};
