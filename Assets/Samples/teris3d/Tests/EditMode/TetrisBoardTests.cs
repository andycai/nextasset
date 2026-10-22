using NUnit.Framework;
using Teris3D.Core;

namespace Teris3D.Tests
{
    /// <summary>棋盘：边界与占位判定、锁块计数、满行消除与上方行下落。</summary>
    public sealed class TetrisBoardTests
    {
        [Test]
        public void CanPlace_RejectsOutsideBoard()
        {
            var board = new TetrisBoard(10, 20);

            Assert.IsTrue(board.CanPlace(TetrominoType.O, 0, 0, 0));
            Assert.IsTrue(board.CanPlace(TetrominoType.O, 0, 8, 0));
            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, -1, 0));
            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, 9, 0));
            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, 0, -1));
            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, 0, 19));
        }

        [Test]
        public void CanPlace_RejectsOccupiedCells()
        {
            var board = new TetrisBoard(10, 20);
            board.Place(TetrominoType.O, 0, 0, 0);

            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, 0, 0));
            Assert.IsFalse(board.CanPlace(TetrominoType.O, 0, 1, 1));
            Assert.IsTrue(board.CanPlace(TetrominoType.O, 0, 2, 0));
        }

        [Test]
        public void Place_MarksCellsAndCountsOccupancy()
        {
            var board = new TetrisBoard(10, 20);
            board.Place(TetrominoType.T, 0, 0, 0);

            Assert.AreEqual(4, board.OccupiedCount);
            Assert.AreEqual((int)TetrominoType.T + 1, board.GetCell(1, 1));
            Assert.IsTrue(board.IsOccupied(0, 1));
            Assert.IsFalse(board.IsOccupied(1, 0));
            Assert.IsFalse(board.IsOccupied(4, 0));
        }

        [Test]
        public void ClearFullLines_RemovesSingleLine()
        {
            var board = new TetrisBoard(10, 20);

            // I 的 R2 在包围盒第 2 行，originY = -1 时正好落在棋盘第 0 行。
            board.Place(TetrominoType.I, 2, 0, -1);
            board.Place(TetrominoType.I, 2, 4, -1);
            board.Place(TetrominoType.I, 2, 6, -1);
            Assert.IsTrue(board.IsFullLine(0));
            Assert.AreEqual(10, board.OccupiedCount);

            Assert.AreEqual(1, board.ClearFullLines());
            Assert.AreEqual(0, board.OccupiedCount);
            Assert.IsFalse(board.IsOccupied(0, 0));
        }

        [Test]
        public void ClearFullLines_RemovesMultipleLines()
        {
            var board = new TetrisBoard(10, 20);
            board.Place(TetrominoType.O, 0, 0, 0);
            board.Place(TetrominoType.O, 0, 2, 0);
            board.Place(TetrominoType.O, 0, 4, 0);
            board.Place(TetrominoType.O, 0, 6, 0);
            board.Place(TetrominoType.O, 0, 8, 0);
            Assert.AreEqual(20, board.OccupiedCount);

            Assert.AreEqual(2, board.ClearFullLines());
            Assert.AreEqual(0, board.OccupiedCount);
        }

        [Test]
        public void ClearFullLines_DropsRowsAbove()
        {
            var board = new TetrisBoard(10, 20);
            board.Place(TetrominoType.I, 2, 0, -1);
            board.Place(TetrominoType.I, 2, 4, -1);
            board.Place(TetrominoType.I, 2, 6, -1);
            board.Place(TetrominoType.O, 0, 0, 2);

            Assert.AreEqual(1, board.ClearFullLines());

            Assert.IsTrue(board.IsOccupied(0, 1));
            Assert.IsTrue(board.IsOccupied(1, 2));
            Assert.IsFalse(board.IsOccupied(0, 3));
            Assert.AreEqual(4, board.OccupiedCount);
        }

        [Test]
        public void Clear_ResetsBoard()
        {
            var board = new TetrisBoard(10, 20);
            board.Place(TetrominoType.L, 0, 0, 0);

            board.Clear();

            Assert.AreEqual(0, board.OccupiedCount);
            Assert.IsFalse(board.IsOccupied(2, 0));
        }

        [Test]
        public void GetCell_ReturnsZeroOutsideBoard()
        {
            var board = new TetrisBoard(4, 4);

            Assert.AreEqual(0, board.GetCell(-1, 0));
            Assert.AreEqual(0, board.GetCell(0, 99));
        }
    }
}
