// Borrow straight RGBA pixels from the current WebAssembly heap. A growing heap can
// detach an earlier view, and the managed array is pinned only during this call.
export function paint(surface, width, height, pixels, address, x, y, w, h) {
  const {canvas, context} = surface;
  if (canvas.width !== width) canvas.width = width;
  if (canvas.height !== height) canvas.height = height;
  const offset = pixels.byteOffset + address;
  const image = surface.image;
  if (!image || image.data.buffer !== pixels.buffer || image.data.byteOffset !== offset ||
      image.width !== width || image.height !== height) {
    const data = new Uint8ClampedArray(pixels.buffer, offset, width * height * 4);
    surface.image = new ImageData(data, width, height);
  }
  context.putImageData(surface.image, 0, 0, x, y, w, h);
}
