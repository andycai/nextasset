using System;

namespace Teris3D.Core
{
    /// <summary>
    /// 棋盘：只保存已锁定的格子，坐标 (0,0) 在左下角。空为 0，否则为 <c>(int)TetrominoType + 1</c>。
    /// </summary>
    public sealed class TetrisBoard
    {
        private readonly int[,] _cells;

        public TetrisBoard(int width, int height)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            Width = width;
            Height = height;
            _cells = new int[width, height];
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>已锁定格子的数量，视图层与测试用它核对棋盘与渲染是否一致。</summary>
        public int OccupiedCount { get; private set; }

        public bool IsInside(int x, int y)
        {
            return x >= 0 && x < Width && y >= 0 && y < Height;
        }

        /// <summary>越界返回 0（视为空），方便视图层直接采样。</summary>
        public int GetCell(int x, int y)
        {
            return IsInside(x, y) ? _cells[x, y] : 0;
        }

        public bool IsOccupied(int x, int y)
        {
            return GetCell(x, y) != 0;
        }

        /// <summary>把骨牌放在包围盒左下角 (originX, originY) 时是否不与边界或已锁定格冲突。</summary>
        public bool CanPlace(TetrominoType type, int rotation, int originX, int originY)
        {
            GridPoint[] cells = TetrominoTable.Cells(type, rotation);
            for (int i = 0; i < cells.Length; i++)
            {
                int x = originX + cells[i].X;
                int y = originY + cells[i].Y;
                if (!IsInside(x, y) || _cells[x, y] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>锁定骨牌，调用方先用 <see cref="CanPlace"/> 确认位置合法。</summary>
        public void Place(TetrominoType type, int rotation, int originX, int originY)
        {
            GridPoint[] cells = TetrominoTable.Cells(type, rotation);
            int mark = (int)type + 1;
            for (int i = 0; i < cells.Length; i++)
            {
                int x = originX + cells[i].X;
                int y = originY + cells[i].Y;
                if (!IsInside(x, y))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(originX), "骨牌超出棋盘: " + type + " (" + originX + "," + originY + ")");
                }

                if (_cells[x, y] == 0)
                {
                    _cells[x, y] = mark;
                    OccupiedCount++;
                }
            }
        }

        public bool IsFullLine(int y)
        {
            if (y < 0 || y >= Height)
            {
                return false;
            }

            for (int x = 0; x < Width; x++)
            {
                if (_cells[x, y] == 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>消掉所有满行并让上方行下落，返回消掉的行数。</summary>
        public int ClearFullLines()
        {
            int cleared = 0;
            for (int y = 0; y < Height; y++)
            {
                if (!IsFullLine(y))
                {
                    continue;
                }

                ClearLine(y);
                cleared++;

                // 上方行已整体下移一格，同一行要继续检查。
                y--;
            }

            return cleared;
        }

        public void Clear()
        {
            Array.Clear(_cells, 0, _cells.Length);
            OccupiedCount = 0;
        }

        private void ClearLine(int y)
        {
            for (int row = y; row < Height - 1; row++)
            {
                for (int x = 0; x < Width; x++)
                {
                    _cells[x, row] = _cells[x, row + 1];
                }
            }

            for (int x = 0; x < Width; x++)
            {
                _cells[x, Height - 1] = 0;
            }

            OccupiedCount -= Width;
        }
    }
}
