// DisVM Blazor surface: byte[] -> Uint8ClampedArray -> ImageData -> canvas.
// No base64. The byte[] is marshalled by Blazor per present call (~4 bytes per
// pixel: 1.2 MB for 640x480), so present at application frame rate, not
// per VM instruction.
window.disvm = {
  present: function (canvas, bytes, width, height) {
    const ctx = canvas.getContext('2d');
    const data = new Uint8ClampedArray(bytes);
    const img = new ImageData(data, width, height);
    ctx.putImageData(img, 0, 0);
  },
  focus: function (canvas) { canvas.focus(); },
  close: function (canvas) { /* nothing to release; component disposal owns state */ }
};
