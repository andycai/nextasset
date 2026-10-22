using System.Collections;
using NUnit.Framework;
using Teris3D.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Teris3D.Tests
{
    /// <summary>
    /// 场景级验证：Teris3D.unity 打开后游戏自启动，方块实例与棋盘状态一致，
    /// 硬降/暂停/重开都经由真实场景对象与 HUD 生效。
    /// </summary>
    public sealed class Teris3DSceneTests
    {
        private const string SceneName = "Teris3D";

        private static IEnumerator LoadScene()
        {
            SceneManager.LoadScene(SceneName);
            yield return null;
            yield return null;
        }

        private static Teris3DGame FindGame()
        {
            var game = Object.FindObjectOfType<Teris3DGame>();
            Assert.IsNotNull(game, "场景里没有 Teris3DGame");
            return game;
        }

        private static int ExpectedVisibleBlocks(Teris3DGame game)
        {
            TetrisGame logic = game.Game;
            int expected = logic.Board.OccupiedCount;
            if (logic.State == TetrisState.Playing || logic.State == TetrisState.Paused)
            {
                expected += 4;
                if (logic.GetGhostY() != logic.CurrentY)
                {
                    expected += 4;
                }
            }

            return expected;
        }

        [UnityTest]
        public IEnumerator Scene_StartsGameWithRenderedPiece()
        {
            yield return LoadScene();

            var game = FindGame();
            Assert.AreEqual(TetrisState.Playing, game.Game.State);
            Assert.AreEqual(0, game.Game.Score);
            Assert.AreEqual(ExpectedVisibleBlocks(game), game.VisibleBlockCount, "渲染的方块数量应与棋盘一致");
            Assert.IsTrue(Camera.main != null, "场景缺少主相机");
        }

        [UnityTest]
        public IEnumerator HardDrop_LocksPieceAndUpdatesHud()
        {
            yield return LoadScene();

            var game = FindGame();
            TetrisGame logic = game.Game;
            logic.HardDrop();
            yield return null;

            Assert.AreEqual(4, logic.Board.OccupiedCount);
            Assert.Greater(logic.Score, 0);
            Assert.AreEqual(ExpectedVisibleBlocks(game), game.VisibleBlockCount);

            foreach (Text text in Object.FindObjectsOfType<Text>())
            {
                if (text.name == "Score")
                {
                    StringAssert.Contains(logic.Score.ToString(), text.text);
                }
            }

            var renderers = Object.FindObjectsOfType<MeshRenderer>();
            Assert.Greater(renderers.Length, 0, "场景里没有任何方块网格");
            foreach (MeshRenderer renderer in renderers)
            {
                Assert.IsNotNull(renderer.sharedMaterial, renderer.name + " 缺少材质");
            }
        }

        [UnityTest]
        public IEnumerator Gravity_MovesPieceWithoutInput()
        {
            yield return LoadScene();

            var game = FindGame();
            int startY = game.Game.CurrentY;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (game.Game.CurrentY == startY && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.Less(game.Game.CurrentY, startY, "重力没有让骨牌下落");
        }

        [UnityTest]
        public IEnumerator Pause_ShowsOverlayAndFreezesPiece()
        {
            yield return LoadScene();

            var game = FindGame();
            game.Game.TogglePause();
            yield return null;

            Assert.AreEqual(TetrisState.Paused, game.Game.State);
            int y = game.Game.CurrentY;
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(y, game.Game.CurrentY, "暂停时不应继续下落");

            Text stateText = null;
            foreach (Text text in Object.FindObjectsOfType<Text>())
            {
                if (text.name == "State")
                {
                    stateText = text;
                }
            }

            Assert.IsNotNull(stateText, "HUD 缺少 State 文本");
            StringAssert.Contains("PAUSED", stateText.text);
        }

        [UnityTest]
        public IEnumerator Restart_ClearsBoardAndScore()
        {
            yield return LoadScene();

            var game = FindGame();
            game.Game.HardDrop();
            game.Game.HardDrop();
            yield return null;
            Assert.Greater(game.Game.Score, 0);

            game.Game.Start(0);
            yield return null;

            Assert.AreEqual(TetrisState.Playing, game.Game.State);
            Assert.AreEqual(0, game.Game.Score);
            Assert.AreEqual(0, game.Game.Board.OccupiedCount);
            Assert.AreEqual(ExpectedVisibleBlocks(game), game.VisibleBlockCount);
        }
    }
}
