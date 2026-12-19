import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Compass,
  Crosshair,
  Eye,
  EyeOff,
  FlipVertical2,
  Maximize2,
  RefreshCw,
  ZoomIn,
  ZoomOut,
} from "lucide-react";
import { Badge, Button, Card } from "@/components/ui";
import {
  buildTerrainCanvas,
  decodeWalkabilityGrid,
  extractPoint,
  isQuestWorldItem,
  landmarkLabel,
  monsterLabel,
  monsterRarityColor,
  poiLabel,
  type HoverTarget,
  type RadarLayerFilters,
} from "@/lib/radar";
import type {
  RadarLiveSnapshot,
  RadarPoint,
  RadarStaticSnapshot,
} from "@/types/supervisor";

interface CameraState {
  x: number;
  y: number;
  zoom: number;
}

interface HitCandidate {
  wx: number;
  wy: number;
  title: string;
  subtitle: string;
  color: string;
  priority: number;
}

const DEFAULT_FILTERS: RadarLayerFilters = {
  enemies: true,
  exits: true,
  questItems: true,
  pois: true,
  path: true,
};

function drawDiamond(
  ctx: CanvasRenderingContext2D,
  sx: number,
  sy: number,
  r: number
) {
  ctx.beginPath();
  ctx.moveTo(sx, sy - r);
  ctx.lineTo(sx + r, sy);
  ctx.lineTo(sx, sy + r);
  ctx.lineTo(sx - r, sy);
  ctx.closePath();
}

export function LiveRadarPage({ active }: { active: boolean }) {
  const [staticData, setStaticData] = useState<RadarStaticSnapshot | null>(null);
  const [liveData, setLiveData] = useState<RadarLiveSnapshot | null>(null);
  const [filters, setFilters] = useState<RadarLayerFilters>(DEFAULT_FILTERS);
  const [centerOnPlayer, setCenterOnPlayer] = useState(true);
  const [flipY, setFlipY] = useState(true);
  const [hoverTarget, setHoverTarget] = useState<HoverTarget | null>(null);
  const [tabVisible, setTabVisible] = useState(() => document.visibilityState === "visible");
  const [lastPollError, setLastPollError] = useState(false);
  const [renderTick, setRenderTick] = useState(0);
  const bumpRender = useCallback(() => setRenderTick((t) => (t + 1) & 0xffff), []);

  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const containerRef = useRef<HTMLDivElement | null>(null);
  const terrainCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const loadedAreaHashRef = useRef<number>(0);
  const fetchingStaticRef = useRef<boolean>(false);
  const cameraRef = useRef<CameraState>({ x: 0, y: 0, zoom: 1.5 });
  const dragRef = useRef<{
    dragging: boolean;
    startX: number;
    startY: number;
    camStartX: number;
    camStartY: number;
  }>({ dragging: false, startX: 0, startY: 0, camStartX: 0, camStartY: 0 });
  const hitCandidatesRef = useRef<HitCandidate[]>([]);
  const [canvasSize, setCanvasSize] = useState({ width: 960, height: 600 });

  // Track browser tab visibility so polling pauses when hidden
  useEffect(() => {
    const onVisibility = () => setTabVisible(document.visibilityState === "visible");
    document.addEventListener("visibilitychange", onVisibility);
    return () => document.removeEventListener("visibilitychange", onVisibility);
  }, []);

  // Track container resize
  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;
    const ro = new ResizeObserver((entries) => {
      for (const entry of entries) {
        const w = Math.max(320, Math.floor(entry.contentRect.width));
        const h = Math.max(380, Math.floor(entry.contentRect.height));
        setCanvasSize({ width: w, height: h });
      }
    });
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const fetchStaticMap = useCallback(async () => {
    if (fetchingStaticRef.current) return;
    fetchingStaticRef.current = true;
    try {
      const res = await fetch("/api/radar/static", { cache: "no-store" });
      if (!res.ok) return;
      const data = (await res.json()) as RadarStaticSnapshot;
      setStaticData(data);
      if (data.inGame && data.areaHash) {
        loadedAreaHashRef.current = data.areaHash;
      } else {
        loadedAreaHashRef.current = 0;
      }
    } catch {
      // Ignore transient network errors
    } finally {
      fetchingStaticRef.current = false;
    }
  }, []);

  // Poll /api/radar/live every 250ms while Radar tab is active and browser tab is visible
  useEffect(() => {
    if (!active || !tabVisible) return;

    let cancelled = false;
    let inFlight = false;
    const poll = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const res = await fetch("/api/radar/live", { cache: "no-store" });
        if (cancelled) return;
        if (!res.ok) {
          setLastPollError(true);
          return;
        }
        const data = (await res.json()) as RadarLiveSnapshot;
        if (cancelled) return;
        setLastPollError(false);
        setLiveData(data);

        const nextHash = data.areaHash ?? 0;
        if (data.inGame && nextHash !== 0 && nextHash !== loadedAreaHashRef.current) {
          void fetchStaticMap();
        } else if (!data.inGame && loadedAreaHashRef.current !== 0) {
          loadedAreaHashRef.current = 0;
          setStaticData({ available: data.available, inGame: false });
        }
      } catch {
        if (!cancelled) setLastPollError(true);
      } finally {
        inFlight = false;
      }
    };

    void fetchStaticMap();
    void poll();
    const timer = window.setInterval(poll, 250);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [active, tabVisible, fetchStaticMap]);

  // Decode Layer0 and build offscreen terrain canvas when staticData or flipY changes
  const decodedGrid = useMemo(() => {
    if (!staticData?.inGame) return null;
    const grid = decodeWalkabilityGrid(staticData);
    if (!grid || !staticData.cols || !staticData.rows) return null;
    return { grid, cols: staticData.cols, rows: staticData.rows };
  }, [staticData]);

  useEffect(() => {
    if (!decodedGrid) {
      terrainCanvasRef.current = null;
      return;
    }
    terrainCanvasRef.current = buildTerrainCanvas(
      decodedGrid.grid,
      decodedGrid.cols,
      decodedGrid.rows,
      flipY
    );
  }, [decodedGrid, flipY]);

  const toWorldCanvasY = useCallback(
    (y: number) => {
      const rows = staticData?.rows ?? 0;
      return flipY && rows > 0 ? rows - 1 - y : y;
    },
    [flipY, staticData?.rows]
  );

  const fitMapToView = useCallback(() => {
    const cols = staticData?.cols ?? 0;
    const rows = staticData?.rows ?? 0;
    if (cols <= 0 || rows <= 0) return;
    const pad = 28;
    const zx = (canvasSize.width - pad * 2) / cols;
    const zy = (canvasSize.height - pad * 2) / rows;
    const zoom = Math.max(0.25, Math.min(8, Math.min(zx, zy)));
    cameraRef.current = { x: cols / 2, y: rows / 2, zoom };
    setCenterOnPlayer(false);
    bumpRender();
  }, [staticData?.cols, staticData?.rows, canvasSize.width, canvasSize.height, bumpRender]);

  // Auto-fit when a new zone loads and playerPos isn't centering yet
  useEffect(() => {
    if (!staticData?.inGame || !staticData.cols || !staticData.rows) return;
    const p = liveData?.player ?? liveData?.playerPos;
    if (!centerOnPlayer || !p) {
      cameraRef.current = {
        x: staticData.cols / 2,
        y: staticData.rows / 2,
        zoom: Math.max(
          0.35,
          Math.min(
            4,
            Math.min(
              (canvasSize.width - 48) / staticData.cols,
              (canvasSize.height - 48) / staticData.rows
            )
          )
        ),
      };
    }
  }, [staticData?.areaHash]);

  // Draw radar scene
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.floor(canvasSize.width * dpr);
    canvas.height = Math.floor(canvasSize.height * dpr);
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.fillStyle = "#080a0f";
    ctx.fillRect(0, 0, canvasSize.width, canvasSize.height);

    const playerPt = liveData?.player ?? liveData?.playerPos ?? null;
    if (centerOnPlayer && playerPt && liveData?.inGame) {
      cameraRef.current.x = playerPt.x;
      cameraRef.current.y = toWorldCanvasY(playerPt.y);
    }

    const cam = cameraRef.current;
    const halfW = canvasSize.width / 2;
    const halfH = canvasSize.height / 2;
    const toScreenX = (wx: number) => halfW + (wx - cam.x) * cam.zoom;
    const toScreenY = (wy: number) => halfH + (wy - cam.y) * cam.zoom;

    const candidates: HitCandidate[] = [];

    // 1. Walkability Terrain
    const terrain = terrainCanvasRef.current;
    if (terrain && staticData?.cols && staticData?.rows) {
      ctx.save();
      ctx.imageSmoothingEnabled = cam.zoom < 1.5;
      const dx = toScreenX(0);
      const dy = toScreenY(0);
      const dw = staticData.cols * cam.zoom;
      const dh = staticData.rows * cam.zoom;
      ctx.drawImage(terrain, dx, dy, dw, dh);
      ctx.restore();
    }

    if (!liveData?.inGame) {
      hitCandidatesRef.current = [];
      return;
    }

    // 2. Path & Exploration
    if (filters.path) {
      const visited = liveData.explorer?.visited ?? liveData.visitedWaypoints ?? [];
      if (visited.length > 0) {
        ctx.fillStyle = "rgba(20, 184, 166, 0.32)";
        for (const pt of visited) {
          const sx = toScreenX(pt.x);
          const sy = toScreenY(toWorldCanvasY(pt.y));
          ctx.fillRect(sx - 1.5, sy - 1.5, 3, 3);
        }
      }

      const frontier = liveData.explorer?.frontier ?? liveData.frontierWaypoints ?? [];
      if (frontier.length > 0) {
        ctx.strokeStyle = "rgba(245, 158, 11, 0.72)";
        ctx.lineWidth = 1.25;
        for (const pt of frontier) {
          const sx = toScreenX(pt.x);
          const sy = toScreenY(toWorldCanvasY(pt.y));
          ctx.beginPath();
          ctx.arc(sx, sy, 3.2, 0, Math.PI * 2);
          ctx.stroke();
        }
      }

      const activeWp = liveData.explorer?.activeWaypoint;
      if (activeWp) {
        const sx = toScreenX(activeWp.x);
        const sy = toScreenY(toWorldCanvasY(activeWp.y));
        ctx.strokeStyle = "#f59e0b";
        ctx.lineWidth = 1.75;
        ctx.beginPath();
        ctx.arc(sx, sy, 6, 0, Math.PI * 2);
        ctx.stroke();
      }

      const pathPts: RadarPoint[] = liveData.activePath ?? [];
      if (pathPts.length > 0) {
        ctx.save();
        ctx.strokeStyle = "#38bdf8";
        ctx.lineWidth = 2;
        ctx.shadowColor = "rgba(56, 189, 248, 0.65)";
        ctx.shadowBlur = 6;
        ctx.beginPath();
        if (playerPt) {
          ctx.moveTo(toScreenX(playerPt.x), toScreenY(toWorldCanvasY(playerPt.y)));
          for (const pt of pathPts) {
            ctx.lineTo(toScreenX(pt.x), toScreenY(toWorldCanvasY(pt.y)));
          }
        } else {
          pathPts.forEach((pt, idx) => {
            const sx = toScreenX(pt.x);
            const sy = toScreenY(toWorldCanvasY(pt.y));
            if (idx === 0) ctx.moveTo(sx, sy);
            else ctx.lineTo(sx, sy);
          });
        }
        ctx.stroke();
        ctx.restore();
      }
    }

    // 3. Static Landmarks & Discovered Exits
    if (filters.exits) {
      const landmarks = staticData?.landmarks ?? [];
      for (const lm of landmarks) {
        const pt = extractPoint(lm);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const label = landmarkLabel(lm);
        const isExit = (lm.category ?? lm.kind ?? "").toLowerCase().includes("exit");
        const color = isExit ? "#22d3ee" : "#94a3b8";

        ctx.fillStyle = isExit ? "rgba(34, 211, 238, 0.25)" : "rgba(148, 163, 184, 0.2)";
        ctx.strokeStyle = color;
        ctx.lineWidth = 1.5;
        drawDiamond(ctx, sx, sy, 5.5);
        ctx.fill();
        ctx.stroke();

        ctx.font = "11px Inter, sans-serif";
        ctx.fillStyle = color;
        ctx.fillText(label, sx + 8, sy + 3);

        candidates.push({
          wx: pt.x,
          wy,
          title: label,
          subtitle: `Landmark (${lm.category ?? lm.kind ?? "Static"})`,
          color,
          priority: 2,
        });
      }

      const exits = liveData.areaTransitions ?? liveData.exits ?? [];
      for (const ex of exits) {
        const pt = extractPoint(ex);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const label = poiLabel(ex, "Area Transition");

        ctx.fillStyle = "rgba(34, 211, 238, 0.35)";
        ctx.strokeStyle = "#22d3ee";
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.arc(sx, sy, 6, 0, Math.PI * 2);
        ctx.fill();
        ctx.stroke();

        ctx.font = "600 11px Inter, sans-serif";
        ctx.fillStyle = "#67e8f9";
        ctx.fillText(label, sx + 9, sy + 4);

        candidates.push({
          wx: pt.x,
          wy,
          title: label,
          subtitle: ex.destinationArea ? `Exit -> ${ex.destinationArea}` : "Area Transition",
          color: "#22d3ee",
          priority: 4,
        });
      }
    }

    // 4. POIs, Chests, MinimapIcons
    if (filters.pois) {
      const chests = liveData.chests ?? [];
      for (const ch of chests) {
        if (ch.isOpened) continue;
        const pt = extractPoint(ch);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const color = ch.isStrongbox ? "#f59e0b" : "#ca8a04";
        ctx.fillStyle = color;
        ctx.fillRect(sx - 2.5, sy - 2.5, 5, 5);

        candidates.push({
          wx: pt.x,
          wy,
          title: poiLabel(ch, ch.isStrongbox ? "Strongbox" : "Chest"),
          subtitle: ch.isStrongbox ? "Strongbox" : "Chest",
          color,
          priority: 1,
        });
      }

      const pois = liveData.sleepingPois ?? liveData.pois ?? [];
      for (const poi of pois) {
        const pt = extractPoint(poi);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const label = poiLabel(poi, "POI");

        ctx.fillStyle = "rgba(168, 85, 247, 0.35)";
        ctx.strokeStyle = "#c084fc";
        ctx.lineWidth = 1.5;
        ctx.beginPath();
        ctx.arc(sx, sy, 4.5, 0, Math.PI * 2);
        ctx.fill();
        ctx.stroke();

        ctx.font = "10.5px Inter, sans-serif";
        ctx.fillStyle = "#d8b4fe";
        ctx.fillText(label, sx + 7, sy + 3);

        candidates.push({
          wx: pt.x,
          wy,
          title: label,
          subtitle: `POI (${poi.category ?? poi.kind ?? "Object"})`,
          color: "#c084fc",
          priority: 3,
        });
      }

      const icons = liveData.minimapIcons ?? [];
      for (const icon of icons) {
        const pt = extractPoint(icon);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const label = poiLabel(icon, "Icon");

        ctx.strokeStyle = "#fbbf24";
        ctx.lineWidth = 1.5;
        drawDiamond(ctx, sx, sy, 4.5);
        ctx.stroke();

        candidates.push({
          wx: pt.x,
          wy,
          title: label,
          subtitle: "Minimap Icon",
          color: "#fbbf24",
          priority: 3,
        });
      }
    }

    // 5. Quest Items & Notable WorldItems
    if (filters.questItems) {
      const items = liveData.worldItems ?? [];
      for (const item of items) {
        const pt = extractPoint(item);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const quest = isQuestWorldItem(item);
        const color = quest ? "#22c55e" : item.isUnique ? "#f97316" : "#eab308";

        ctx.fillStyle = color;
        ctx.strokeStyle = "#080a0f";
        ctx.lineWidth = 1;
        drawDiamond(ctx, sx, sy, quest ? 6.5 : 4.5);
        ctx.fill();
        ctx.stroke();

        if (quest || item.isUnique) {
          ctx.font = "600 11px Inter, sans-serif";
          ctx.fillStyle = color;
          ctx.fillText(item.name ?? "Item", sx + 8, sy + 3);
        }

        candidates.push({
          wx: pt.x,
          wy,
          title: item.name ?? "World Item",
          subtitle: quest
            ? "Quest Item"
            : `${item.rarity ?? "Normal"} ${item.itemClass ?? "Item"}`,
          color,
          priority: quest ? 6 : 3,
        });
      }
    }

    // 6. Live Monsters
    if (filters.enemies) {
      const monsters = liveData.monsters ?? [];
      for (const m of monsters) {
        if (m.isAlive === false) continue;
        const pt = extractPoint(m);
        if (!pt) continue;
        const wy = toWorldCanvasY(pt.y);
        const sx = toScreenX(pt.x);
        const sy = toScreenY(wy);
        const color = monsterRarityColor(m.rarity);
        const rLower = (m.rarity ?? "Normal").toLowerCase();
        const radius = rLower.includes("unique")
          ? 6
          : rLower.includes("rare")
          ? 4.8
          : rLower.includes("magic")
          ? 3.8
          : 3;

        if (rLower.includes("unique")) {
          ctx.strokeStyle = "rgba(249, 115, 22, 0.55)";
          ctx.lineWidth = 2;
          ctx.beginPath();
          ctx.arc(sx, sy, radius + 3, 0, Math.PI * 2);
          ctx.stroke();
        }

        ctx.fillStyle = color;
        ctx.beginPath();
        ctx.arc(sx, sy, radius, 0, Math.PI * 2);
        ctx.fill();

        const hp = typeof m.hpPct === "number" ? ` (${Math.round(m.hpPct)}%)` : "";
        candidates.push({
          wx: pt.x,
          wy,
          title: `${monsterLabel(m)}${hp}`,
          subtitle: `${m.rarity ?? "Normal"} Monster`,
          color,
          priority: rLower.includes("unique") ? 5 : rLower.includes("rare") ? 4 : 2,
        });
      }
    }

    // 7. Player Marker
    if (playerPt) {
      const wy = toWorldCanvasY(playerPt.y);
      const sx = toScreenX(playerPt.x);
      const sy = toScreenY(wy);

      ctx.strokeStyle = "rgba(16, 185, 129, 0.45)";
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(sx, sy, 9, 0, Math.PI * 2);
      ctx.stroke();

      ctx.fillStyle = "#10b981";
      ctx.strokeStyle = "#ffffff";
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(sx, sy, 5, 0, Math.PI * 2);
      ctx.fill();
      ctx.stroke();

      candidates.push({
        wx: playerPt.x,
        wy,
        title: liveData.player?.name ?? liveData.playerName ?? "Player",
        subtitle: liveData.player?.level ? `Level ${liveData.player.level}` : "Local Player",
        color: "#10b981",
        priority: 7,
      });
    }

    hitCandidatesRef.current = candidates;
  }, [
    canvasSize,
    staticData,
    liveData,
    filters,
    centerOnPlayer,
    flipY,
    toWorldCanvasY,
    renderTick,
  ]);

  // Non-passive wheel zoom handler so preventDefault() stops page scrolling cleanly.
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const onWheel = (e: WheelEvent) => {
      e.preventDefault();
      const rect = canvas.getBoundingClientRect();
      const mx = e.clientX - rect.left;
      const my = e.clientY - rect.top;
      const cam = cameraRef.current;
      const factor = e.deltaY < 0 ? 1.18 : 1 / 1.18;
      const nextZoom = Math.max(0.25, Math.min(12, cam.zoom * factor));

      if (!centerOnPlayer) {
        const halfW = canvasSize.width / 2;
        const halfH = canvasSize.height / 2;
        const wx = cam.x + (mx - halfW) / cam.zoom;
        const wy = cam.y + (my - halfH) / cam.zoom;
        cam.x = wx - (mx - halfW) / nextZoom;
        cam.y = wy - (my - halfH) / nextZoom;
      }
      cam.zoom = nextZoom;
      bumpRender();
    };
    canvas.addEventListener("wheel", onWheel, { passive: false });
    return () => canvas.removeEventListener("wheel", onWheel);
  }, [centerOnPlayer, canvasSize.width, canvasSize.height, bumpRender]);

  const handleMouseDown = (e: React.MouseEvent<HTMLCanvasElement>) => {
    if (e.button !== 0) return;
    dragRef.current = {
      dragging: true,
      startX: e.clientX,
      startY: e.clientY,
      camStartX: cameraRef.current.x,
      camStartY: cameraRef.current.y,
    };
  };

  const handleMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const mx = e.clientX - rect.left;
    const my = e.clientY - rect.top;

    if (dragRef.current.dragging) {
      const dx = e.clientX - dragRef.current.startX;
      const dy = e.clientY - dragRef.current.startY;
      if (Math.abs(dx) > 3 || Math.abs(dy) > 3) {
        if (centerOnPlayer) setCenterOnPlayer(false);
        cameraRef.current.x = dragRef.current.camStartX - dx / cameraRef.current.zoom;
        cameraRef.current.y = dragRef.current.camStartY - dy / cameraRef.current.zoom;
        bumpRender();
      }
      return;
    }

    const cam = cameraRef.current;
    const halfW = canvasSize.width / 2;
    const halfH = canvasSize.height / 2;
    let best: HitCandidate | null = null;
    let bestScore = Infinity;

    for (const c of hitCandidatesRef.current) {
      const sx = halfW + (c.wx - cam.x) * cam.zoom;
      const sy = halfH + (c.wy - cam.y) * cam.zoom;
      const dist = Math.hypot(mx - sx, my - sy);
      if (dist <= 13) {
        const weighted = dist - c.priority * 0.8;
        if (weighted < bestScore) {
          bestScore = weighted;
          best = c;
        }
      }
    }

    if (best) {
      const origY =
        flipY && staticData?.rows ? staticData.rows - 1 - Math.round(best.wy) : Math.round(best.wy);
      setHoverTarget({
        screenX: mx,
        screenY: my,
        title: best.title,
        subtitle: best.subtitle,
        coords: `(${Math.round(best.wx)}, ${origY})`,
        color: best.color,
      });
    } else {
      setHoverTarget(null);
    }
  };

  const stopDrag = () => {
    dragRef.current.dragging = false;
  };

  const toggleFilter = (key: keyof RadarLayerFilters) => {
    setFilters((prev) => ({ ...prev, [key]: !prev[key] }));
  };

  const adjustZoom = (mult: number) => {
    cameraRef.current.zoom = Math.max(0.25, Math.min(12, cameraRef.current.zoom * mult));
    bumpRender();
  };

  const inGame = Boolean(liveData?.inGame);
  const playerPt = liveData?.player ?? liveData?.playerPos;
  const objectives = liveData?.questObjectives ?? [];

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            Live Zone Radar
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            {inGame
              ? `${staticData?.areaName ?? liveData?.areaName ?? "Unknown Zone"}${
                  staticData?.areaLevel ? ` • Lv ${staticData.areaLevel}` : ""
                } • Hash ${liveData?.areaHash ?? 0}${
                  staticData?.cols && staticData?.rows
                    ? ` • ${staticData.cols}×${staticData.rows}`
                    : ""
                }${playerPt ? ` • Player (${playerPt.x}, ${playerPt.y})` : ""}`
              : "Full-zone Layer0 walkability, landmarks, exits, quest items & live entities"}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={lastPollError ? "err" : inGame ? "ok" : "warn"}>
            <span
              className={`h-1.5 w-1.5 rounded-full ${
                lastPollError
                  ? "bg-[var(--accent-crimson)]"
                  : inGame
                  ? "bg-[var(--accent-emerald)]"
                  : "bg-[var(--accent-amber)]"
              }`}
            />
            {lastPollError ? "Bridge Offline" : inGame ? "In Game (250ms)" : "Not In Game"}
          </Badge>
          <Button size="sm" tone="ghost" onClick={() => void fetchStaticMap()}>
            <RefreshCw className="h-3.5 w-3.5" />
            Reload Terrain
          </Button>
        </div>
      </div>

      {/* Controls Bar */}
      <Card className="p-3">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex flex-wrap items-center gap-1.5">
            {(
              [
                ["enemies", "Enemies"],
                ["exits", "Exits / Landmarks"],
                ["questItems", "Quest Items"],
                ["pois", "POIs"],
                ["path", "Path"],
              ] as Array<[keyof RadarLayerFilters, string]>
            ).map(([key, label]) => {
              const on = filters[key];
              return (
                <button
                  key={key}
                  type="button"
                  onClick={() => toggleFilter(key)}
                  className={`inline-flex items-center gap-1.5 rounded-lg border px-2.5 py-1 text-xs font-medium transition ${
                    on
                      ? "border-[rgba(212,175,55,0.45)] bg-[var(--accent-gold-soft)] text-[var(--accent-gold)]"
                      : "border-[var(--border-muted)] bg-white/[0.02] text-[var(--text-muted)] hover:text-[var(--text-secondary)]"
                  }`}
                >
                  {on ? <Eye className="h-3 w-3" /> : <EyeOff className="h-3 w-3" />}
                  {label}
                </button>
              );
            })}
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <Button
              size="sm"
              tone={centerOnPlayer ? "primary" : "ghost"}
              onClick={() => setCenterOnPlayer((v) => !v)}
            >
              <Crosshair className="h-3.5 w-3.5" />
              Center Player
            </Button>
            <Button
              size="sm"
              tone={flipY ? "primary" : "ghost"}
              onClick={() => setFlipY((v) => !v)}
              title="Toggle North-Up Y-axis orientation"
            >
              <FlipVertical2 className="h-3.5 w-3.5" />
              North Up
            </Button>
            <Button size="sm" tone="ghost" onClick={() => adjustZoom(0.8)} title="Zoom Out">
              <ZoomOut className="h-3.5 w-3.5" />
            </Button>
            <Button size="sm" tone="ghost" onClick={() => adjustZoom(1.25)} title="Zoom In">
              <ZoomIn className="h-3.5 w-3.5" />
            </Button>
            <Button size="sm" tone="ghost" onClick={fitMapToView} title="Fit Whole Zone">
              <Maximize2 className="h-3.5 w-3.5" />
              Fit
            </Button>
          </div>
        </div>
      </Card>

      {/* Main Canvas Viewport */}
      <Card className="relative overflow-hidden p-0">
        <div
          ref={containerRef}
          className="relative h-[calc(100vh-310px)] min-h-[480px] w-full bg-[#080a0f]"
        >
          <canvas
            ref={canvasRef}
            onMouseDown={handleMouseDown}
            onMouseMove={handleMouseMove}
            onMouseUp={stopDrag}
            onMouseLeave={() => {
              stopDrag();
              setHoverTarget(null);
            }}
            onDoubleClick={fitMapToView}
            className="block h-full w-full cursor-grab active:cursor-grabbing"
          />

          {!inGame && (
            <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center gap-2 text-center">
              <Compass className="h-9 w-9 text-[var(--text-muted)] opacity-60" />
              <div className="text-sm font-medium text-[var(--text-secondary)]">
                {lastPollError
                  ? "Waiting for DPB2 MarketBridge (127.0.0.1:17889)..."
                  : "DPB2 is connected but not currently in a zone."}
              </div>
              <div className="text-xs text-[var(--text-muted)]">
                Enter an area in PoE2 with ForbiddenRitesBot running to stream live terrain &amp; entities.
              </div>
            </div>
          )}

          {hoverTarget && (
            <div
              className="pointer-events-none absolute z-20 rounded-lg border border-[var(--border-subtle)] bg-[#0f131c]/95 px-2.5 py-1.5 text-xs shadow-xl backdrop-blur"
              style={{
                left: Math.min(canvasSize.width - 210, hoverTarget.screenX + 14),
                top: Math.max(8, hoverTarget.screenY - 12),
              }}
            >
              <div className="flex items-center gap-1.5 font-semibold text-[var(--text-primary)]">
                <span
                  className="inline-block h-2 w-2 rounded-full"
                  style={{ backgroundColor: hoverTarget.color }}
                />
                {hoverTarget.title}
              </div>
              <div className="text-[0.7rem] text-[var(--text-muted)]">
                {hoverTarget.subtitle} • <span className="font-mono">{hoverTarget.coords}</span>
              </div>
            </div>
          )}
        </div>

        {/* Legend Footer */}
        <div className="flex flex-wrap items-center justify-between gap-3 border-t border-[var(--border-muted)] bg-[var(--bg-surface)] px-4 py-2.5 text-[0.72rem] text-[var(--text-muted)]">
          <div className="flex flex-wrap items-center gap-4">
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full bg-[#10b981] ring-1 ring-white" />
              Player
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2 w-2 rounded-full bg-[#e2e8f0]" />
              Normal
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full bg-[#60a5fa]" />
              Magic
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full bg-[#facc15]" />
              Rare
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full bg-[#f97316]" />
              Unique
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rotate-45 bg-[#22c55e]" />
              Quest Item
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full border border-[#22d3ee] bg-[#22d3ee]/30" />
              Exit / Landmark
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2.5 w-2.5 rounded-full bg-[#c084fc]" />
              POI
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-0.5 w-4 bg-[#38bdf8]" />
              Active Path
            </span>
          </div>

          <div className="font-mono text-[0.7rem]">
            Wheel: Zoom • Drag: Pan • Double-Click: Fit
          </div>
        </div>
      </Card>

      {/* Active Quest Objectives */}
      {objectives.length > 0 && (
        <Card className="p-3.5">
          <div className="mb-1.5 text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--accent-gold)]">
            Active Quest Objectives
          </div>
          <div className="flex flex-wrap gap-2">
            {objectives.map((obj, idx) => {
              const text =
                typeof obj === "string"
                  ? obj
                  : [obj.title, obj.content].filter(Boolean).join(": ");
              return (
                <Badge key={idx} tone="ghost">
                  {text}
                </Badge>
              );
            })}
          </div>
        </Card>
      )}
    </div>
  );
}
