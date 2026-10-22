using System;

namespace Teris3D.Core
{
    public enum TetrisState
    {
        Ready,
        Playing,
        Paused,
        GameOver,
    }

    /// <summary>
    /// 纯逻辑的俄罗斯方块：重力、移动、旋转、锁块、消行与计分。不引用 UnityEngine，
    /// 输入与渲染都由 <c>Teris3DGame</c> 驱动，因此可以直接在 EditMode 测试里跑完整局。
    /// </summary>
    public sealed class TetrisGame
    {
        public const int DefaultWidth = 10;
        public const int DefaultHeight = 20;

        private const float BaseDropInterval = 0.8f;
        private const float DropIntervalStep = 0.07f;
        private const float MinDropInterval = 0.08f;
        private const int LinesPerLevel = 10;

        private static readonly int[] LineScores = { 0, 100, 300, 500, 800 };
        private static readonly int[] KickOffsetsX = { 0, -1, 1, -2, 2 };

        private readonly TetrominoType[] _bag = new TetrominoType[7];
        private Random _random;
        private int _bagIndex = 7;
        private float _dropTimer;

        public TetrisGame(int width = DefaultWidth, int height = DefaultHeight)
        {
            Board = new TetrisBoard(width, height);
            _random = new Random();
        }

        /// <summary>棋盘状态、当前骨牌或计分发生变化时触发，视图层据此重绘。</summary>
        public event Action Changed;

        public TetrisBoard Board { get; }

        public TetrisState State { get; private set; } = TetrisState.Ready;

        public TetrominoType CurrentType { get; private set; }

        public int CurrentRotation { get; private set; }

        public int CurrentX { get; private set; }

        public int CurrentY { get; private set; }

        public TetrominoType NextType { get; private set; }

        public int Score { get; private set; }

        public int Lines { get; private set; }

        public int Level => Lines / LinesPerLevel + 1;

        /// <summary>当前等级下的自然下落间隔（秒）。</summary>
        public float DropInterval
        {
            get
            {
                float interval = BaseDropInterval - (Level - 1) * DropIntervalStep;
                return interval < MinDropInterval ? MinDropInterval : interval;
            }
        }

        /// <summary>开始一局。seed 为 0 时用随机种子，否则用固定种子以便复现。</summary>
        public void Start(int seed = 0)
        {
            _random = seed == 0 ? new Random() : new Random(seed);
            _bagIndex = _bag.Length;
            Board.Clear();
            Score = 0;
            Lines = 0;
            _dropTimer = 0f;
            State = TetrisState.Playing;
            NextType = NextFromBag();
            Spawn();
        }

        /// <summary>推进自然下落。返回 false 表示这一帧没有任何变化。</summary>
        public bool Tick(float deltaTime)
        {
            if (State != TetrisState.Playing || deltaTime <= 0f)
            {
                return false;
            }

            _dropTimer += deltaTime;
            bool moved = false;
            while (_dropTimer >= DropInterval)
            {
                _dropTimer -= DropInterval;
                if (StepDown())
                {
                    moved = true;
                    continue;
                }

                LockCurrentPiece();
                break;
            }

            if (moved)
            {
                Changed?.Invoke();
            }

            return moved;
        }

        public bool MoveLeft()
        {
            return TryShift(-1);
        }

        public bool MoveRight()
        {
            return TryShift(1);
        }

        /// <summary>下落一格并加 1 分；已落地时直接锁块。</summary>
        public bool SoftDrop()
        {
            if (State != TetrisState.Playing)
            {
                return false;
            }

            _dropTimer = 0f;
            if (StepDown())
            {
                Score += 1;
                Changed?.Invoke();
                return true;
            }

            LockCurrentPiece();
            return false;
        }

        /// <summary>直接落到底并锁块，返回下落格数。</summary>
        public int HardDrop()
        {
            if (State != TetrisState.Playing)
            {
                return 0;
            }

            int dropped = 0;
            while (StepDown())
            {
                dropped++;
            }

            Score += dropped * 2;
            LockCurrentPiece();
            return dropped;
        }

        public bool RotateClockwise()
        {
            return TryRotate(1);
        }

        public bool RotateCounterClockwise()
        {
            return TryRotate(-1);
        }

        public void TogglePause()
        {
            if (State == TetrisState.Playing)
            {
                State = TetrisState.Paused;
            }
            else if (State == TetrisState.Paused)
            {
                State = TetrisState.Playing;
            }

            Changed?.Invoke();
        }

        /// <summary>当前骨牌直接下落到此位置后所在的原点 Y，供视图画落点提示。</summary>
        public int GetGhostY()
        {
            int y = CurrentY;
            while (Board.CanPlace(CurrentType, CurrentRotation, CurrentX, y - 1))
            {
                y--;
            }

            return y;
        }

        private bool StepDown()
        {
            if (!Board.CanPlace(CurrentType, CurrentRotation, CurrentX, CurrentY - 1))
            {
                return false;
            }

            CurrentY--;
            return true;
        }

        private bool TryShift(int directionX)
        {
            if (State != TetrisState.Playing)
            {
                return false;
            }

            if (!Board.CanPlace(CurrentType, CurrentRotation, CurrentX + directionX, CurrentY))
            {
                return false;
            }

            CurrentX += directionX;
            Changed?.Invoke();
            return true;
        }

        private bool TryRotate(int direction)
        {
            if (State != TetrisState.Playing)
            {
                return false;
            }

            int rotation = ((CurrentRotation + direction) % TetrominoTable.RotationCount
                + TetrominoTable.RotationCount) % TetrominoTable.RotationCount;

            for (int i = 0; i < KickOffsetsX.Length; i++)
            {
                if (ApplyRotation(rotation, CurrentX + KickOffsetsX[i], CurrentY))
                {
                    return true;
                }
            }

            // 贴顶的 I 竖放需要向上让一格才转得动。
            return ApplyRotation(rotation, CurrentX, CurrentY + 1);
        }

        private bool ApplyRotation(int rotation, int x, int y)
        {
            if (!Board.CanPlace(CurrentType, rotation, x, y))
            {
                return false;
            }

            CurrentRotation = rotation;
            CurrentX = x;
            CurrentY = y;
            Changed?.Invoke();
            return true;
        }

        /// <summary>把当前骨牌就地锁定、结算消行并生成下一块。重力触底、软降与硬降都走这里。</summary>
        public void LockCurrentPiece()
        {
            Board.Place(CurrentType, CurrentRotation, CurrentX, CurrentY);
            int cleared = Board.ClearFullLines();
            if (cleared > 0)
            {
                // 计分乘数取消行前的等级。
                Score += LineScores[cleared] * Level;
                Lines += cleared;
            }

            Spawn();
        }

        private void Spawn()
        {
            CurrentType = NextType;
            NextType = NextFromBag();
            CurrentRotation = 0;
            CurrentX = (Board.Width - TetrominoTable.Size(CurrentType)) / 2;
            CurrentY = Board.Height - TetrominoTable.Size(CurrentType);
            _dropTimer = 0f;

            if (!Board.CanPlace(CurrentType, CurrentRotation, CurrentX, CurrentY))
            {
                State = TetrisState.GameOver;
            }

            Changed?.Invoke();
        }

        private TetrominoType NextFromBag()
        {
            if (_bagIndex >= _bag.Length)
            {
                for (int i = 0; i < _bag.Length; i++)
                {
                    _bag[i] = (TetrominoType)i;
                }

                for (int i = _bag.Length - 1; i > 0; i--)
                {
                    int j = _random.Next(i + 1);
                    TetrominoType swap = _bag[i];
                    _bag[i] = _bag[j];
                    _bag[j] = swap;
                }

                _bagIndex = 0;
            }

            return _bag[_bagIndex++];
        }
    }
}
