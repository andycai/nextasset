namespace Teris3D.Core
{
    /// <summary>骨牌格的整数坐标，原点在包围盒左下角，+Y 向上。</summary>
    public readonly struct GridPoint
    {
        public GridPoint(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X { get; }

        public int Y { get; }

        public override string ToString()
        {
            return "(" + X + "," + Y + ")";
        }
    }

    /// <summary>
    /// 四格骨牌的四个旋转态，按 SRS 标准摆放。每个形状用字符画描述，每行自上而下，
    /// 'X' 表示实心格；字符画的第一行对应包围盒最高一行。
    /// </summary>
    public static class TetrominoTable
    {
        /// <summary>每种骨牌都有四个旋转态。</summary>
        public const int RotationCount = 4;

        private static readonly string[][][] Shapes =
        {
            // I
            new[]
            {
                new[] { "....", "XXXX", "....", "...." },
                new[] { "..X.", "..X.", "..X.", "..X." },
                new[] { "....", "....", "XXXX", "...." },
                new[] { ".X..", ".X..", ".X..", ".X.." },
            },
            // O
            new[]
            {
                new[] { "XX", "XX" },
                new[] { "XX", "XX" },
                new[] { "XX", "XX" },
                new[] { "XX", "XX" },
            },
            // T
            new[]
            {
                new[] { ".X.", "XXX", "..." },
                new[] { ".X.", ".XX", ".X." },
                new[] { "...", "XXX", ".X." },
                new[] { ".X.", "XX.", ".X." },
            },
            // S
            new[]
            {
                new[] { ".XX", "XX.", "..." },
                new[] { ".X.", ".XX", "..X" },
                new[] { "...", ".XX", "XX." },
                new[] { "X..", "XX.", ".X." },
            },
            // Z
            new[]
            {
                new[] { "XX.", ".XX", "..." },
                new[] { "..X", ".XX", ".X." },
                new[] { "...", "XX.", ".XX" },
                new[] { ".X.", "XX.", "X.." },
            },
            // J
            new[]
            {
                new[] { "X..", "XXX", "..." },
                new[] { ".XX", ".X.", ".X." },
                new[] { "...", "XXX", "..X" },
                new[] { ".X.", ".X.", "XX." },
            },
            // L
            new[]
            {
                new[] { "..X", "XXX", "..." },
                new[] { ".X.", ".X.", ".XX" },
                new[] { "...", "XXX", "X.." },
                new[] { "XX.", ".X.", ".X." },
            },
        };

        private static readonly GridPoint[][][] CellCache = BuildCellCache();

        /// <summary>返回骨牌包围盒边长：I 是 4，O 是 2，其余是 3。</summary>
        public static int Size(TetrominoType type)
        {
            return Shapes[(int)type][0].Length;
        }

        /// <summary>返回指定旋转态下四个格子的坐标，数组每次返回同一实例，调用方不要修改。</summary>
        public static GridPoint[] Cells(TetrominoType type, int rotation)
        {
            int index = ((rotation % RotationCount) + RotationCount) % RotationCount;
            return CellCache[(int)type][index];
        }

        private static GridPoint[][][] BuildCellCache()
        {
            var cache = new GridPoint[Shapes.Length][][];
            for (int type = 0; type < Shapes.Length; type++)
            {
                cache[type] = new GridPoint[RotationCount][];
                for (int rotation = 0; rotation < RotationCount; rotation++)
                {
                    string[] rows = Shapes[type][rotation];
                    int size = rows.Length;
                    var points = new GridPoint[4];
                    int count = 0;
                    for (int row = 0; row < size; row++)
                    {
                        for (int column = 0; column < rows[row].Length; column++)
                        {
                            if (rows[row][column] != 'X')
                            {
                                continue;
                            }

                            points[count++] = new GridPoint(column, size - 1 - row);
                        }
                    }

                    if (count != 4)
                    {
                        throw new System.InvalidOperationException(
                            "骨牌形状必须恰好填满四格: " + type + " rotation " + rotation);
                    }

                    cache[type][rotation] = points;
                }
            }

            return cache;
        }
    }
}
