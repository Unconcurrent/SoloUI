// Retain a scrolling viewport as circular rows in the canvas upload buffer.
// An offset moves the rows without copying them. Fixed headers and gutters stay in place.
export function movePixels(surface, width, height, x, y, w, h, dx, dy) {
  const {canvas, context, words} = surface;
  if (!words || canvas.width !== width || canvas.height !== height || context.isContextLost?.()) return false;
  const top = y - Math.max(dy, 0), bottom = top + h + Math.abs(dy);
  let band = surface.band;
  if (band && (dx || x !== band.left || x + w !== band.right || top !== band.top || bottom !== band.bottom)) {
    straighten(surface, band);
    band = surface.band = null;
  }
  if (!dx) {
    band ??= surface.band = {left:x, right:x+w, top, bottom, offset:0};
    const rows = bottom - top;
    band.offset = (band.offset + rows - dy) % rows;
    uploadRows(surface, null, 0, x, y, w, h, band);
  } else {
    const step = dy > 0 ? -1 : 1;
    let dest = (dy > 0 ? y + h - 1 : y) * width + x;
    for (let row = 0; row < h; row++, dest += step * width) {
      const source = dest - dy * width - dx;
      words.copyWithin(dest, source, source + w);
    }
    context.putImageData(surface.image, 0, 0, x, y, w, h);
  }
  return true;
}

// Before changing viewports, rotate the old rows in place using one scratch row.
function straighten(surface, {left, right, top, bottom, offset}) {
  if (!offset) return;
  const {words, image} = surface;
  const width = image.width, w = right - left, rows = bottom - top;
  const scratch = surface.scratch ??= new Uint32Array(width);
  let remaining = rows;
  for (let cycle = 0; remaining; cycle++) {
    let dest = (top + cycle) * width + left;
    scratch.set(words.subarray(dest, dest + w));
    for (let row = cycle; ; ) {
      row = (row + offset) % rows;
      remaining--;
      if (row === cycle) break;
      const source = (top + row) * width + left;
      words.copyWithin(dest, source, source + w);
      dest = source;
    }
    words.set(scratch.subarray(0, w), dest);
  }
}

export function paint(surface, width, height, pixels, address, x, y, w, h) {
  const { canvas, context } = surface;
  if (!surface.image || canvas.width !== width || canvas.height !== height) {
    canvas.width = width;
    canvas.height = height;
    surface.image = context.createImageData(width, height);
    surface.words = new Uint32Array(surface.image.data.buffer);
    surface.band = surface.scratch = null;
  }
  if (surface.band && x <= surface.band.left && x+w >= surface.band.right &&
      y <= surface.band.top && y+h >= surface.band.bottom) surface.band = null;
  const band = surface.band;
  if (!band || !band.offset || x + w <= band.left || x >= band.right || y + h <= band.top || y >= band.bottom) {
    upload(surface, pixels, address, x, y, w, h, 0);
    return;
  }
  const l = Math.max(x, band.left), r = Math.min(x+w, band.right);
  const t = Math.max(y, band.top), b = Math.min(y+h, band.bottom);
  if (y < t) upload(surface, pixels, address, x, y, w, t-y, 0);
  if (b < y+h) upload(surface, pixels, address, x, b, w, y+h-b, 0);
  if (x < l) upload(surface, pixels, address, x, t, l-x, b-t, 0);
  if (r < x+w) upload(surface, pixels, address, r, t, x+w-r, b-t, 0);
  uploadRows(surface, pixels, address, l, t, r-l, b-t, band);
}

function uploadRows(surface, pixels, address, x, y, w, h, {top, bottom, offset}) {
  const split = bottom - offset;
  if (y < split) upload(surface, pixels, address, x, y, w, Math.min(h, split-y), offset);
  if (y+h > split) {
    const start = Math.max(y, split);
    upload(surface, pixels, address, x, start, w, y+h-start, top-split);
  }
}

function upload(surface, pixels, address, x, y, w, h, offset) {
  if (pixels) convertPixels(surface, pixels, address, x, y, w, h, offset);
  surface.context.putImageData(surface.image, 0, -offset, x, y+offset, w, h);
}

function convertPixels(surface, pixels, address, x, y, w, h, offset) {
  const {image, words:target} = surface;
  const {width} = image;
  const rgba = image.data;
  const words = new Uint32Array(pixels.buffer, pixels.byteOffset + address, width * image.height);
  // The source is premultiplied BGRA. Most of a window is opaque.
  const shift = offset * width;
  for (let row = y; row < y + h; row++) {
    let i = row * width + x;
    const end = i + w;
    while (i < end) {
      const pixel = words[i];
      if ((pixel >>> 24) === 255) {
        target[i + shift] = (pixel & 0xff00ff00) | ((pixel & 255) << 16) | ((pixel >>> 16) & 255);
      } else {
        const alpha = pixel >>> 24, dest = (i + shift) * 4;
        const factor = alpha ? 255 / alpha : 1;
        rgba[dest] = ((pixel >>> 16) & 255) * factor;
        rgba[dest + 1] = ((pixel >>> 8) & 255) * factor;
        rgba[dest + 2] = (pixel & 255) * factor;
        rgba[dest + 3] = alpha;
      }
      i++;
    }
  }
}
