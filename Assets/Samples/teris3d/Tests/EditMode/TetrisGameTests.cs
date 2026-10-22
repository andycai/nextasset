using NUnit.Framework;
using Teris3D.Core;

namespace Teris3D.Tests
{
    /// <summary>游戏流程：生成、自然下落、移动、旋转、锁块、消行计分、暂停与结束。</summary>
    public sealed class TetrisGameTests
    {
        private const int Seed = 20261022;

        private static TetrisGame NewGame(int width = 10, int height = 20)
        {
            var game = new TetrisGame(width, height);
            game.Start(Seed);
            return game;
        }

        [Test]
        public void Start_PutsPieceAtTopAndResetsScore()
        {
            var game = NewGame();

            Assert.AreEqual(TetrisState.Playing, game.State);
            Assert.AreEqual(0, game.Score);
            Assert.AreEqual(0, game.Lines);
            Assert.AreEqual(1, game.Level);
            Assert.AreEqual(0, game.CurrentRotation);
            Assert.AreEqual(
                game.Board.Height - TetrominoTable.Size(game.CurrentType),
                game.CurrentY);
            Assert.IsTrue(game.Board.CanPlace(game.CurrentType, 0, game.CurrentX, game.CurrentY));
        }

        [Test]
        public void Start_WithSameSeed_ProducesSameSequence()
        {
            var first = NewGame();
            var second = NewGame();

            for (int i = 0; i < 12; i++)
            {
                Assert.AreEqual(first.CurrentType, second.CurrentType, "第 " + i + " 块");
                Assert.AreEqual(first.NextType, second.NextType, "第 " + i + " 块的下一块");
                first.HardDrop();
                second.HardDrop();
            }
        }

        [Test]
        public void Tick_AccumulatesTimeUntilDropInterval()
        {
            var game = NewGame();
            int startY = game.CurrentY;
            float half = game.DropInterval * 0.5f;

            Assert.IsFalse(game.Tick(half));
            Assert.AreEqual(startY, game.CurrentY);

            Assert.IsTrue(game.Tick(half + 0.001f));
            Assert.AreEqual(startY - 1, game.CurrentY);
        }

        [Test]
        public void Tick_LocksPieceAfterReachingFloor()
        {
            var game = NewGame();
            for (int i = 0; i < 40 && game.Board.OccupiedCount == 0; i++)
            {
                game.Tick(game.DropInterval);
            }

            Assert.Greater(game.Board.OccupiedCount, 0, "骨牌始终没有落地锁定");
            Assert.AreEqual(
                game.Board.Height - TetrominoTable.Size(game.CurrentType),
                game.CurrentY,
                "锁定后应生成新骨牌");
            Assert.IsTrue(game.Board.CanPlace(game.CurrentType, game.CurrentRotation, game.CurrentX, game.CurrentY));
        }

        [Test]
        public void MoveLeftAndRight_StopAtWalls()
        {
            var game = NewGame();
            int startX = game.CurrentX;

            Assert.IsTrue(game.MoveLeft());
            Assert.AreEqual(startX - 1, game.CurrentX);

            int leftCount = 0;
            while (game.MoveLeft())
            {
                leftCount++;
                Assert.Less(leftCount, 20, "向左越过了边界");
            }

            Assert.IsFalse(game.Board.CanPlace(game.CurrentType, game.CurrentRotation, game.CurrentX - 1, game.CurrentY));

            int rightCount = 0;
            while (game.MoveRight())
            {
                rightCount++;
                Assert.Less(rightCount, 20, "向右越过了边界");
            }

            Assert.IsFalse(game.Board.CanPlace(game.CurrentType, game.CurrentRotation, game.CurrentX + 1, game.CurrentY));
        }

        [Test]
        public void RotateClockwise_CyclesFourStates()
        {
            var game = NewGame();

            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(i, game.CurrentRotation, "第 " + i + " 次旋转前");
                Assert.IsTrue(game.RotateClockwise(), "第 " + i + " 次旋转失败");
            }

            Assert.AreEqual(0, game.CurrentRotation);
        }

        [Test]
        public void RotateCounterClockwise_WrapsToThirdState()
        {
            var game = NewGame();

            Assert.IsTrue(game.RotateCounterClockwise());
            Assert.AreEqual(TetrominoTable.RotationCount - 1, game.CurrentRotation);
        }

        [Test]
        public void SoftDrop_MovesOneRowAndScores()
        {
            var game = NewGame();
            int startY = game.CurrentY;

            Assert.IsTrue(game.SoftDrop());
            Assert.AreEqual(startY - 1, game.CurrentY);
            Assert.AreEqual(1, game.Score);
        }

        [Test]
        public void HardDrop_FallsToFloorAndLocks()
        {
            var game = NewGame();
            int expectedDrop = game.CurrentY - game.GetGhostY();

            int dropped = game.HardDrop();

            Assert.AreEqual(expectedDrop, dropped);
            Assert.AreEqual(expectedDrop * 2, game.Score);
            Assert.AreEqual(4, game.Board.OccupiedCount, "硬降后应锁定四格");
            Assert.AreEqual(
                game.Board.Height - TetrominoTable.Size(game.CurrentType),
                game.CurrentY,
                "硬降后应生成新骨牌");
        }

        [Test]
        public void LockCurrentPiece_ScoresClearedLines()
        {
            var game = NewGame();

            // 铺满第 0、1 行（五块 O 刚好盖住 10 列），再锁一块让它结算这两行。
            game.Board.Place(TetrominoType.O, 0, 0, 0);
            game.Board.Place(TetrominoType.O, 0, 2, 0);
            game.Board.Place(TetrominoType.O, 0, 4, 0);
            game.Board.Place(TetrominoType.O, 0, 6, 0);
            game.Board.Place(TetrominoType.O, 0, 8, 0);

            game.LockCurrentPiece();

            Assert.AreEqual(2, game.Lines);
            Assert.AreEqual(300, game.Score);
            Assert.AreEqual(4, game.Board.OccupiedCount, "消掉 20 格后只剩刚锁定的骨牌");
        }

        [Test]
        public void LockCurrentPiece_ScoresTetris()
        {
            var game = NewGame();

            game.Board.Place(TetrominoType.O, 0, 0, 0);
            game.Board.Place(TetrominoType.O, 0, 2, 0);
            game.Board.Place(TetrominoType.O, 0, 4, 0);
            game.Board.Place(TetrominoType.O, 0, 6, 0);
            game.Board.Place(TetrominoType.O, 0, 8, 0);
            game.Board.Place(TetrominoType.O, 0, 0, 2);
            game.Board.Place(TetrominoType.O, 0, 2, 2);
            game.Board.Place(TetrominoType.O, 0, 4, 2);
            game.Board.Place(TetrominoType.O, 0, 6, 2);
            game.Board.Place(TetrominoType.O, 0, 8, 2);
            Assert.AreEqual(40, game.Board.OccupiedCount, "应当铺满四行");

            game.LockCurrentPiece();

            Assert.AreEqual(4, game.Lines);
            Assert.AreEqual(800, game.Score);
        }

        [Test]
        public void TogglePause_FreezesGravity()
        {
            var game = NewGame();
            int y = game.CurrentY;

            game.TogglePause();
            Assert.AreEqual(TetrisState.Paused, game.State);
            Assert.IsFalse(game.Tick(game.DropInterval * 3f));
            Assert.AreEqual(y, game.CurrentY);

            game.TogglePause();
            Assert.AreEqual(TetrisState.Playing, game.State);
            Assert.IsTrue(game.Tick(game.DropInterval));
        }

        [Test]
        public void HardDropUntilTop_EndsGame()
        {
            var game = NewGame();

            for (int i = 0; i < 400 && game.State == TetrisState.Playing; i++)
            {
                while (game.MoveLeft())
                {
                }

                game.HardDrop();
            }

            Assert.AreEqual(TetrisState.GameOver, game.State, "堆到顶部应结束游戏");
            Assert.IsFalse(game.MoveLeft(), "结束后不再接受操作");
        }

        [Test]
        public void Changed_FiresOnPieceMovement()
        {
            var game = NewGame();
            int changes = 0;
            game.Changed += () => changes++;

            game.MoveLeft();
            game.RotateClockwise();
            game.SoftDrop();

            Assert.GreaterOrEqual(changes, 3);
        }

        [Test]
        public void GetGhostY_IsLowestPlaceableRow()
        {
            var game = NewGame();
            int ghostY = game.GetGhostY();

            Assert.LessOrEqual(ghostY, game.CurrentY);
            Assert.IsTrue(game.Board.CanPlace(game.CurrentType, game.CurrentRotation, game.CurrentX, ghostY));
            Assert.IsFalse(game.Board.CanPlace(game.CurrentType, game.CurrentRotation, game.CurrentX, ghostY - 1));
        }

        [Test]
        public void DropInterval_ShrinksWithLevel()
        {
            var game = NewGame();
            Assert.AreEqual(0.8f, game.DropInterval, 0.0001f);

            // 三局满行把 Lines 推到 10；每局后清空棋盘只是为了继续铺行，不影响计分。
            for (int round = 0; round < 3; round++)
            {
                FillFullRows(game, round < 2 ? 4 : 2);
                game.LockCurrentPiece();
                game.Board.Clear();
            }

            Assert.AreEqual(10, game.Lines);
            Assert.AreEqual(2, game.Level);
            Assert.AreEqual(0.73f, game.DropInterval, 0.0001f);
        }

        private static void FillFullRows(TetrisGame game, int rowCount)
        {
            // I 的 R2 在包围盒第 2 行，originY = row - 1 时正好落在第 row 行。
            for (int row = 0; row < rowCount; row++)
            {
                game.Board.Place(TetrominoType.I, 2, 0, row - 1);
                game.Board.Place(TetrominoType.I, 2, 4, row - 1);
                game.Board.Place(TetrominoType.I, 2, 6, row - 1);
            }
        }
    }
}
