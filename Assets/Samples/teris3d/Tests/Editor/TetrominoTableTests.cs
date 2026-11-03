using System.Collections.Generic;
using NUnit.Framework;
using Teris3D.Core;

namespace Teris3D.Tests
{
    /// <summary>骨牌形状表：四个旋转态都要正好四格、落在包围盒内，且旋转编号可以任意取模。</summary>
    public sealed class TetrominoTableTests
    {
        private static IEnumerable<TetrominoType> AllTypes()
        {
            yield return TetrominoType.I;
            yield return TetrominoType.O;
            yield return TetrominoType.T;
            yield return TetrominoType.S;
            yield return TetrominoType.Z;
            yield return TetrominoType.J;
            yield return TetrominoType.L;
        }

        [Test]
        public void Size_MatchesSrsBoxes()
        {
            Assert.AreEqual(4, TetrominoTable.Size(TetrominoType.I));
            Assert.AreEqual(2, TetrominoTable.Size(TetrominoType.O));
            foreach (TetrominoType type in AllTypes())
            {
                if (type == TetrominoType.I || type == TetrominoType.O)
                {
                    continue;
                }

                Assert.AreEqual(3, TetrominoTable.Size(type), type.ToString());
            }
        }

        [Test]
        public void Cells_AlwaysFourPointsInsideBox()
        {
            foreach (TetrominoType type in AllTypes())
            {
                int size = TetrominoTable.Size(type);
                for (int rotation = 0; rotation < TetrominoTable.RotationCount; rotation++)
                {
                    GridPoint[] cells = TetrominoTable.Cells(type, rotation);
                    Assert.AreEqual(4, cells.Length, type + " rotation " + rotation);
                    var seen = new HashSet<string>();
                    foreach (GridPoint cell in cells)
                    {
                        Assert.GreaterOrEqual(cell.X, 0, type + " rotation " + rotation);
                        Assert.GreaterOrEqual(cell.Y, 0, type + " rotation " + rotation);
                        Assert.Less(cell.X, size, type + " rotation " + rotation);
                        Assert.Less(cell.Y, size, type + " rotation " + rotation);
                        Assert.IsTrue(seen.Add(cell.ToString()), "旋转态里有重复格: " + type + " " + cell);
                    }
                }
            }
        }

        [Test]
        public void Cells_RotateClockwise()
        {
            // T 的 R0 与 R1 必须是不同形状，否则旋转在逻辑上等同于原地不动。
            GridPoint[] r0 = TetrominoTable.Cells(TetrominoType.T, 0);
            GridPoint[] r1 = TetrominoTable.Cells(TetrominoType.T, 1);
            Assert.AreNotEqual(Describe(r0), Describe(r1));
        }

        [Test]
        public void Cells_WrapRotationIndex()
        {
            foreach (TetrominoType type in AllTypes())
            {
                Assert.AreEqual(
                    Describe(TetrominoTable.Cells(type, 0)),
                    Describe(TetrominoTable.Cells(type, TetrominoTable.RotationCount)));
                Assert.AreEqual(
                    Describe(TetrominoTable.Cells(type, TetrominoTable.RotationCount - 1)),
                    Describe(TetrominoTable.Cells(type, -1)));
            }
        }

        private static string Describe(GridPoint[] cells)
        {
            var points = new List<string>();
            foreach (GridPoint cell in cells)
            {
                points.Add(cell.ToString());
            }

            points.Sort(string.CompareOrdinal);
            return string.Join(" ", points);
        }
    }
}
