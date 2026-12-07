// 8 köşeli İznik/Selçuklu yıldızı: üst üste iki kare (biri 45° döndürülmüş). Data URI SVG olarak döner.
export function starPattern(stroke: string, opacity: number, size = 48): string {
  const c = size / 2
  const a = size * 0.15
  const b = size - a
  const r = size * 0.42
  const svg =
    `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 ${size} ${size}">` +
    `<g fill="none" stroke="${stroke}" stroke-opacity="${opacity}" stroke-width="1">` +
    `<polygon points="${a},${a} ${b},${a} ${b},${b} ${a},${b}"/>` +
    `<polygon points="${c},${c - r} ${c + r},${c} ${c},${c + r} ${c - r},${c}"/>` +
    `</g></svg>`
  return `url("data:image/svg+xml,${encodeURIComponent(svg)}")`
}
