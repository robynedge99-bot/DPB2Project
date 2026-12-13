import type {
  RadarLandmark,
  RadarMonster,
  RadarPoi,
  RadarPoint,
  RadarStaticSnapshot,
  RadarWorldItem,
} from "@/types/supervisor";

export interface RadarLayerFilters {
  enemies: boolean;
  exits: boolean;
  questItems: boolean;
  pois: boolean;
  path: boolean;
}

export interface HoverTarget {
  screenX: number;
  screenY: number;
  title: string;
  subtitle: string;
  coords: string;
  color: string;
}

export function extractPoint(item?: { pos?: RadarPoint; lastSeenPosition?: RadarPoint; x?: number; y?: number } | null): RadarPoint | null {
  if (!item) return null;
  if (item.pos && typeof item.pos.x === "number" && typeof item.pos.y === "number") {
    return item.pos;
  }
  if (item.lastSeenPosition && typeof item.lastSeenPosition.x === "number" && typeof item.lastSeenPosition.y === "number") {
    return item.lastSeenPosition;
  }
  if (typeof item.x === "number" && typeof item.y === "number") {
    return { x: item.x, y: item.y };
  }
  return null;
}

function decodeBase64ToBytes(b64: string): Uint8Array {
  const binary = atob(b64);
  const len = binary.length;
  const bytes = new Uint8Array(len);
  for (let i = 0; i < len; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  return bytes;
}

/**
 * Decodes Layer0 walkability data from base64 raw bytes, 4-bit nibbles, or [count, value] RLE bytes
 * into a flat 0/1 Uint8Array of length cols * rows (1 = walkable, 0 = wall/blocked).
 */
export function decodeWalkabilityGrid(staticData: RadarStaticSnapshot): Uint8Array | null {
  const cols = staticData.cols ?? 0;
  const rows = staticData.rows ?? 0;
  const b64 = staticData.layer0 ?? staticData.walkability ?? staticData.grid;
  if (cols <= 0 || rows <= 0 || !b64) return null;

  let raw: Uint8Array;
  try {
    raw = decodeBase64ToBytes(b64);
  } catch {
    return null;
  }

  const totalCells = cols * rows;
  const out = new Uint8Array(totalCells);
  const enc = (staticData.layer0Encoding ?? staticData.walkabilityEncoding ?? staticData.encoding ?? "").toLowerCase();
  const bytesPerRow = staticData.bytesPerRow ?? Math.ceil(cols / 2);

  // 1. Explicit RLE or RLE auto-detect: [count, value] pairs
  if (enc.includes("rle") || (raw.length !== totalCells && raw.length !== bytesPerRow * rows && raw.length % 2 === 0)) {
    let idx = 0;
    let isBinary = true;
    for (let i = 1; i < raw.length; i += 2) {
      if (raw[i] > 1) {
        isBinary = false;
        break;
      }
    }
    const threshold = isBinary ? 1 : 3;
    for (let i = 0; i + 1 < raw.length && idx < totalCells; i += 2) {
      const count = raw[i];
      const val = raw[i + 1] >= threshold ? 1 : 0;
      const end = Math.min(totalCells, idx + count);
      out.fill(val, idx, end);
      idx = end;
    }
    if (idx > 0) return out;
  }

  // 2. 4-bit nibble-packed Layer0 (standard PoE2 TerrainData.Layer0)
  if (enc.includes("nibble") || (raw.length === bytesPerRow * rows && bytesPerRow < cols)) {
    for (let y = 0; y < rows; y++) {
      const rowOffset = y * bytesPerRow;
      const outRow = y * cols;
      for (let x = 0; x < cols; x++) {
        const b = raw[rowOffset + (x >> 1)] ?? 0;
        const nibble = (x & 1) === 0 ? b & 0x0f : (b >> 4) & 0x0f;
        out[outRow + x] = nibble >= 3 ? 1 : 0;
      }
    }
    return out;
  }

  // 3. Raw 1-byte-per-cell
  if (raw.length >= totalCells) {
    let isBinary = true;
    const sampleLimit = Math.min(totalCells, 4096);
    for (let i = 0; i < sampleLimit; i++) {
      if (raw[i] > 1) {
        isBinary = false;
        break;
      }
    }
    const threshold = isBinary ? 1 : 3;
    for (let i = 0; i < totalCells; i++) {
      out[i] = raw[i] >= threshold ? 1 : 0;
    }
    return out;
  }

  return null;
}

/**
 * Renders the decoded walkability grid onto an offscreen canvas with crisp wall-edge outlines.
 */
export function buildTerrainCanvas(
  grid: Uint8Array,
  cols: number,
  rows: number,
  flipY: boolean
): HTMLCanvasElement {
  const canvas = document.createElement("canvas");
  canvas.width = cols;
  canvas.height = rows;
  const ctx = canvas.getContext("2d");
  if (!ctx) return canvas;

  const img = ctx.createImageData(cols, rows);
  const data = img.data;

  for (let y = 0; y < rows; y++) {
    const destY = flipY ? rows - 1 - y : y;
    const srcRow = y * cols;
    const destRow = destY * cols;

    for (let x = 0; x < cols; x++) {
      const walkable = grid[srcRow + x] === 1;
      const p = (destRow + x) * 4;

      if (walkable) {
        // Walkable floor: muted slate-navy
        data[p] = 28;
        data[p + 1] = 37;
        data[p + 2] = 54;
        data[p + 3] = 255;
      } else {
        // Check 4-neighbors to draw crisp wall edges next to walkable cells
        const adjWalkable =
          (x > 0 && grid[srcRow + x - 1] === 1) ||
          (x + 1 < cols && grid[srcRow + x + 1] === 1) ||
          (y > 0 && grid[(y - 1) * cols + x] === 1) ||
          (y + 1 < rows && grid[(y + 1) * cols + x] === 1);

        if (adjWalkable) {
          data[p] = 72;
          data[p + 1] = 90;
          data[p + 2] = 120;
          data[p + 3] = 230;
        } else {
          data[p] = 0;
          data[p + 1] = 0;
          data[p + 2] = 0;
          data[p + 3] = 0;
        }
      }
    }
  }

  ctx.putImageData(img, 0, 0);
  return canvas;
}

export function monsterRarityColor(rarity?: string): string {
  const r = (rarity ?? "Normal").toLowerCase();
  if (r.includes("unique")) return "#f97316";
  if (r.includes("rare")) return "#facc15";
  if (r.includes("magic")) return "#60a5fa";
  return "#e2e8f0";
}

export function isQuestWorldItem(item: RadarWorldItem): boolean {
  if (item.isQuest || item.isQuestItem) return true;
  const cls = (item.itemClass ?? "").toLowerCase();
  const name = (item.name ?? "").toLowerCase();
  return cls.includes("quest") || name.includes("quest");
}

export function landmarkLabel(lm: RadarLandmark): string {
  return lm.label ?? lm.name ?? lm.tile ?? lm.kind ?? "Landmark";
}

export function poiLabel(poi: RadarPoi, fallback: string): string {
  return poi.label ?? poi.name ?? poi.destinationArea ?? poi.kind ?? poi.category ?? fallback;
}

export function monsterLabel(m: RadarMonster): string {
  return m.name ?? "Monster";
}
