using System;
using System.Collections.Generic;
using DreamPoeBot.Common;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Compact bitmask representation of Path of Exile 2 TerrainData.Layer0 walkability and explored cells,
    /// with O(cells) BFS frontier discovery and BFS-guided intermediate step generation.
    /// </summary>
    public sealed class Layer0ExplorationGrid
    {
        public int Cols { get; }
        public int Rows { get; }
        public int CellCount => Cols * Rows;

        private readonly byte[] _walkableMask;
        private readonly byte[] _exploredMask;

        // Reusable BFS scratch buffers (single-threaded bot loop)
        private int[] _bfsQueue;
        private int[] _bfsParent;
        private int[] _bfsVisitStamp;
        private int _bfsStampCounter;

        private Layer0ExplorationGrid(int cols, int rows, byte[] walkableMask)
        {
            Cols = cols;
            Rows = rows;
            _walkableMask = walkableMask;
            _exploredMask = new byte[walkableMask.Length];
        }

        public static Layer0ExplorationGrid FromRawLayer0(byte[] rawLayer0, int tileCols, int tileRows, int bytesPerRow, int tileGridCells = 23)
        {
            if (rawLayer0 == null || tileCols <= 0 || tileRows <= 0 || bytesPerRow <= 0 || tileGridCells <= 0)
                return null;

            int gridCols = tileCols * tileGridCells;
            int gridRows = tileRows * tileGridCells;
            int maxColsByStride = bytesPerRow * 2;
            if (gridCols > maxColsByStride)
                gridCols = maxColsByStride;
            if (gridCols <= 0 || gridRows <= 0)
                return null;

            long totalCellsLong = (long)gridCols * gridRows;
            if (totalCellsLong <= 0 || totalCellsLong > 16_000_000L)
                return null;

            int totalCells = (int)totalCellsLong;
            var walkable = new byte[(totalCells + 7) >> 3];
            int rawLen = rawLayer0.Length;

            for (int y = 0; y < gridRows; y++)
            {
                int rowByteOffset = y * bytesPerRow;
                int rowCellOffset = y * gridCols;
                for (int x = 0; x < gridCols; x++)
                {
                    int rawIdx = rowByteOffset + (x >> 1);
                    if (rawIdx >= rawLen)
                        break;

                    byte packed = rawLayer0[rawIdx];
                    byte nibble = (byte)((x & 1) == 0 ? (packed & 0x0F) : ((packed >> 4) & 0x0F));
                    if (nibble >= 3)
                    {
                        int bitIdx = rowCellOffset + x;
                        walkable[bitIdx >> 3] |= (byte)(1 << (bitIdx & 7));
                    }
                }
            }

            return new Layer0ExplorationGrid(gridCols, gridRows, walkable);
        }

        public static Layer0ExplorationGrid FromWalkablePredicate(int cols, int rows, Func<int, int, bool> isWalkable)
        {
            if (cols <= 0 || rows <= 0 || isWalkable == null)
                return null;

            int totalCells = cols * rows;
            var walkable = new byte[(totalCells + 7) >> 3];
            for (int y = 0; y < rows; y++)
            {
                int rowOffset = y * cols;
                for (int x = 0; x < cols; x++)
                {
                    if (isWalkable(x, y))
                    {
                        int bitIdx = rowOffset + x;
                        walkable[bitIdx >> 3] |= (byte)(1 << (bitIdx & 7));
                    }
                }
            }
            return new Layer0ExplorationGrid(cols, rows, walkable);
        }

        public bool IsInBounds(int x, int y)
        {
            return (uint)x < (uint)Cols && (uint)y < (uint)Rows;
        }

        public bool IsWalkable(int x, int y)
        {
            if (!IsInBounds(x, y))
                return false;
            int bitIdx = y * Cols + x;
            return (_walkableMask[bitIdx >> 3] & (1 << (bitIdx & 7))) != 0;
        }

        public bool IsExplored(int x, int y)
        {
            if (!IsInBounds(x, y))
                return false;
            int bitIdx = y * Cols + x;
            return (_exploredMask[bitIdx >> 3] & (1 << (bitIdx & 7))) != 0;
        }

        private void SetExploredBit(int bitIdx)
        {
            _exploredMask[bitIdx >> 3] |= (byte)(1 << (bitIdx & 7));
        }

        public void MarkExploredRadius(int centerX, int centerY, int radius)
        {
            if (radius < 0)
                return;

            int minX = Math.Max(0, centerX - radius);
            int maxX = Math.Min(Cols - 1, centerX + radius);
            int minY = Math.Max(0, centerY - radius);
            int maxY = Math.Min(Rows - 1, centerY + radius);
            long rSq = (long)radius * radius;

            for (int y = minY; y <= maxY; y++)
            {
                long dy = y - centerY;
                long dySq = dy * dy;
                int rowOffset = y * Cols;
                for (int x = minX; x <= maxX; x++)
                {
                    long dx = x - centerX;
                    if (dx * dx + dySq > rSq)
                        continue;
                    int bitIdx = rowOffset + x;
                    byte bit = (byte)(1 << (bitIdx & 7));
                    int byteIdx = bitIdx >> 3;
                    if ((_walkableMask[byteIdx] & bit) != 0)
                        _exploredMask[byteIdx] |= bit;
                }
            }
        }

        public byte[] ExportExploredMask()
        {
            var copy = new byte[_exploredMask.Length];
            Buffer.BlockCopy(_exploredMask, 0, copy, 0, _exploredMask.Length);
            return copy;
        }

        public bool ImportExploredMask(byte[] mask)
        {
            if (mask == null || mask.Length != _exploredMask.Length)
                return false;
            Buffer.BlockCopy(mask, 0, _exploredMask, 0, _exploredMask.Length);
            return true;
        }

        private void EnsureBfsBuffers()
        {
            int n = CellCount;
            if (_bfsQueue == null || _bfsQueue.Length < n)
            {
                _bfsQueue = new int[n];
                _bfsParent = new int[n];
                _bfsVisitStamp = new int[n];
                _bfsStampCounter = 1;
            }
            else
            {
                _bfsStampCounter++;
                if (_bfsStampCounter == int.MaxValue)
                {
                    Array.Clear(_bfsVisitStamp, 0, _bfsVisitStamp.Length);
                    _bfsStampCounter = 1;
                }
            }
        }

        private bool TrySnapToWalkable(int x, int y, int maxRadius, out int sx, out int sy)
        {
            if (IsWalkable(x, y))
            {
                sx = x;
                sy = y;
                return true;
            }

            for (int r = 1; r <= maxRadius; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                            continue;
                        int nx = x + dx;
                        int ny = y + dy;
                        if (IsWalkable(nx, ny))
                        {
                            sx = nx;
                            sy = ny;
                            return true;
                        }
                    }
                }
            }

            sx = 0;
            sy = 0;
            return false;
        }

        public bool FindNearestUnexploredCellBfs(
            int startX,
            int startY,
            out Vector2i target,
            Func<int, int, bool> isCellBlocked = null,
            int minDistanceFromStart = 0)
        {
            target = Vector2i.Zero;
            if (!TrySnapToWalkable(startX, startY, 16, out int sx, out int sy))
                return false;

            EnsureBfsBuffers();
            int stamp = _bfsStampCounter;
            int startIdx = sy * Cols + sx;
            int head = 0;
            int tail = 0;

            _bfsQueue[tail++] = startIdx;
            _bfsVisitStamp[startIdx] = stamp;

            long minDistSq = (long)minDistanceFromStart * minDistanceFromStart;
            int fallbackTargetIdx = -1;

            while (head < tail)
            {
                int cur = _bfsQueue[head++];
                int cx = cur % Cols;
                int cy = cur / Cols;

                if (!IsExplored(cx, cy) && (isCellBlocked == null || !isCellBlocked(cx, cy)))
                {
                    long dx = cx - startX;
                    long dy = cy - startY;
                    if (dx * dx + dy * dy >= minDistSq)
                    {
                        target = new Vector2i(cx, cy);
                        return true;
                    }
                    if (fallbackTargetIdx < 0)
                        fallbackTargetIdx = cur;
                }

                // 4-connected neighbors
                if (cx + 1 < Cols)
                {
                    int nIdx = cur + 1;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cx - 1 >= 0)
                {
                    int nIdx = cur - 1;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cy + 1 < Rows)
                {
                    int nIdx = cur + Cols;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cy - 1 >= 0)
                {
                    int nIdx = cur - Cols;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
            }

            if (fallbackTargetIdx >= 0)
            {
                target = new Vector2i(fallbackTargetIdx % Cols, fallbackTargetIdx / Cols);
                return true;
            }

            return false;
        }

        public bool FindGuidedStepTowardBfs(
            int startX,
            int startY,
            int goalX,
            int goalY,
            float stepDistance,
            out Vector2i stepTarget,
            Func<int, int, bool> isCellBlocked = null)
        {
            stepTarget = Vector2i.Zero;
            if (stepDistance <= 1f)
                return false;

            if (!TrySnapToWalkable(startX, startY, 16, out int sx, out int sy))
                return false;

            int gx = Math.Clamp(goalX, 0, Cols - 1);
            int gy = Math.Clamp(goalY, 0, Rows - 1);
            TrySnapToWalkable(gx, gy, 16, out int snappedGx, out int snappedGy);
            int targetGx = IsWalkable(snappedGx, snappedGy) ? snappedGx : gx;
            int targetGy = IsWalkable(snappedGx, snappedGy) ? snappedGy : gy;

            EnsureBfsBuffers();
            int stamp = _bfsStampCounter;
            int startIdx = sy * Cols + sx;
            int head = 0;
            int tail = 0;

            _bfsQueue[tail++] = startIdx;
            _bfsVisitStamp[startIdx] = stamp;
            _bfsParent[startIdx] = -1;

            int bestIdx = startIdx;
            long bestGoalDistSq = (long)(sx - targetGx) * (sx - targetGx) + (long)(sy - targetGy) * (sy - targetGy);

            while (head < tail)
            {
                int cur = _bfsQueue[head++];
                int cx = cur % Cols;
                int cy = cur / Cols;

                long gdx = cx - targetGx;
                long gdy = cy - targetGy;
                long gDistSq = gdx * gdx + gdy * gdy;
                if (gDistSq < bestGoalDistSq && (isCellBlocked == null || !isCellBlocked(cx, cy)))
                {
                    bestGoalDistSq = gDistSq;
                    bestIdx = cur;
                }
                if (gDistSq <= 9)
                {
                    bestIdx = cur;
                    break;
                }

                if (cx + 1 < Cols)
                {
                    int nIdx = cur + 1;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsParent[nIdx] = cur;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cx - 1 >= 0)
                {
                    int nIdx = cur - 1;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsParent[nIdx] = cur;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cy + 1 < Rows)
                {
                    int nIdx = cur + Cols;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsParent[nIdx] = cur;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
                if (cy - 1 >= 0)
                {
                    int nIdx = cur - Cols;
                    if (_bfsVisitStamp[nIdx] != stamp && (_walkableMask[nIdx >> 3] & (1 << (nIdx & 7))) != 0)
                    {
                        _bfsVisitStamp[nIdx] = stamp;
                        _bfsParent[nIdx] = cur;
                        _bfsQueue[tail++] = nIdx;
                    }
                }
            }

            if (bestIdx == startIdx)
                return false;

            // Walk back from bestIdx to startIdx and pick the node along the path closest to stepDistance from start
            double stepSq = (double)stepDistance * stepDistance;
            int chosenIdx = bestIdx;
            int cursor = bestIdx;
            while (cursor != -1 && cursor != startIdx)
            {
                int px = cursor % Cols;
                int py = cursor / Cols;
                long dx = px - sx;
                long dy = py - sy;
                double dSq = (double)dx * dx + (double)dy * dy;
                if (dSq <= stepSq && (isCellBlocked == null || !isCellBlocked(px, py)))
                {
                    chosenIdx = cursor;
                    break;
                }
                cursor = _bfsParent[cursor];
            }

            if (chosenIdx == startIdx)
                return false;

            stepTarget = new Vector2i(chosenIdx % Cols, chosenIdx / Cols);
            return true;
        }

        public static float DistancePointToSegment(Vector2i pt, Vector2i segA, Vector2i segB)
        {
            float abx = segB.X - segA.X;
            float aby = segB.Y - segA.Y;
            float lenSq = abx * abx + aby * aby;
            if (lenSq <= 1e-3f)
                return pt.Distance(segA);

            float apx = pt.X - segA.X;
            float apy = pt.Y - segA.Y;
            float t = (apx * abx + apy * aby) / lenSq;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;

            float projX = segA.X + t * abx;
            float projY = segA.Y + t * aby;
            float dx = pt.X - projX;
            float dy = pt.Y - projY;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static bool IsInForwardCorridor(Vector2i origin, Vector2i objective, Vector2i candidate, float maxLateralDeviation = 60f)
        {
            if (origin == Vector2i.Zero || objective == Vector2i.Zero || origin == objective)
                return true;

            long dirX = objective.X - origin.X;
            long dirY = objective.Y - origin.Y;
            long candX = candidate.X - origin.X;
            long candY = candidate.Y - origin.Y;
            long dot = candX * dirX + candY * dirY;
            if (dot < 0)
                return false;

            float lateral = DistancePointToSegment(candidate, origin, objective);
            return lateral <= maxLateralDeviation;
        }
    }
}
