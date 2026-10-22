using System.Collections.Generic;
using Teris3D.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Teris3D
{
    /// <summary>
    /// 场景驱动层：把 <see cref="TetrisGame"/> 的状态映射成 3D 方块与 HUD，并处理键盘输入。
    /// 玩法逻辑不依赖 UnityEngine，因此这里只负责表现与输入映射。
    /// </summary>
    /// <remarks>
    /// 操作：←/A →/D 移动，↓/S 软降，↑/W/X 顺时针旋转，Z 逆时针旋转，
    /// 空格硬降，P 暂停，R 重开。
    /// </remarks>
    public sealed class Teris3DGame : MonoBehaviour
    {
        private const float MoveRepeatDelay = 0.17f;
        private const float MoveRepeatInterval = 0.05f;
        private const float SoftDropInterval = 0.06f;

        [Header("Rendering")]
        [SerializeField]
        [Tooltip("方块实例的模板，由 Teris3D 构建脚本生成。")]
        private GameObject _blockPrefab;

        [SerializeField]
        [Tooltip("方块实例的父节点，留空则挂在本对象下。")]
        private Transform _blockRoot;

        [SerializeField]
        [Tooltip("按 I,O,T,S,Z,J,L 顺序排列的七种方块材质。")]
        private Material[] _pieceMaterials;

        [SerializeField]
        [Tooltip("落点提示材质（半透明）。")]
        private Material _ghostMaterial;

        [SerializeField]
        [Tooltip("一个棋盘格对应的世界尺寸。")]
        private float _cellSize = 1f;

        [SerializeField]
        [Range(0.5f, 1f)]
        [Tooltip("方块相对格子的缩放，留出缝隙看起来更像一块块立方体。")]
        private float _blockScale = 0.94f;

        [SerializeField]
        [Tooltip("是否绘制落点提示。")]
        private bool _showGhost = true;

        [Header("Rules")]
        [SerializeField]
        private int _boardWidth = TetrisGame.DefaultWidth;

        [SerializeField]
        private int _boardHeight = TetrisGame.DefaultHeight;

        [SerializeField]
        [Tooltip("固定随机种子，0 表示每局随机。")]
        private int _seed;

        [Header("HUD")]
        [SerializeField]
        private Text _scoreText;

        [SerializeField]
        private Text _levelText;

        [SerializeField]
        private Text _linesText;

        [SerializeField]
        private Text _nextText;

        [SerializeField]
        [Tooltip("暂停与结束提示。")]
        private Text _stateText;

        private readonly List<GameObject> _pool = new List<GameObject>();
        private readonly List<MeshRenderer> _poolRenderers = new List<MeshRenderer>();
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private MaterialPropertyBlock _propertyBlock;
        private int _usedBlocks;
        private int _moveDirection;
        private bool _moveRepeated;
        private float _moveRepeatTimer;
        private float _softDropTimer;

        /// <summary>玩法逻辑层，供冒烟脚本读取。</summary>
        public TetrisGame Game { get; private set; }

        /// <summary>当前可见的方块实例数量，用于核对渲染与棋盘是否一致。</summary>
        public int VisibleBlockCount => _usedBlocks;

        private void Awake()
        {
            if (_pieceMaterials == null || _pieceMaterials.Length < 7)
            {
                Debug.LogError("teris3d: 需要七种方块材质，当前数量不足。", this);
            }

            Game = new TetrisGame(_boardWidth, _boardHeight);
            Game.Changed += Refresh;
        }

        private void Start()
        {
            Game.Start(_seed);
        }

        private void OnDestroy()
        {
            if (Game != null)
            {
                Game.Changed -= Refresh;
            }
        }

        private void Update()
        {
            HandleKeyboard();
            Game.Tick(Time.deltaTime);
        }

        private void HandleKeyboard()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                ResetRepeatState();
                Game.Start(_seed);
                return;
            }

            if (Input.GetKeyDown(KeyCode.P))
            {
                Game.TogglePause();
                return;
            }

            if (Game.State != TetrisState.Playing)
            {
                return;
            }

            HandleHorizontalInput();
            HandleSoftDropInput();

            if (Input.GetKeyDown(KeyCode.UpArrow)
                || Input.GetKeyDown(KeyCode.W)
                || Input.GetKeyDown(KeyCode.X))
            {
                Game.RotateClockwise();
            }

            if (Input.GetKeyDown(KeyCode.Z))
            {
                Game.RotateCounterClockwise();
            }

            if (Input.GetKeyDown(KeyCode.Space))
            {
                Game.HardDrop();
            }
        }

        private void HandleHorizontalInput()
        {
            int pressed = 0;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                pressed = -1;
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                pressed = 1;
            }

            if (pressed != 0)
            {
                _moveDirection = pressed;
                _moveRepeated = false;
                _moveRepeatTimer = 0f;
                Shift(pressed);
                return;
            }

            if (_moveDirection == 0)
            {
                return;
            }

            if (!IsMoveKeyHeld(_moveDirection))
            {
                _moveDirection = 0;
                return;
            }

            _moveRepeatTimer += Time.deltaTime;
            if (_moveRepeatTimer < (_moveRepeated ? MoveRepeatInterval : MoveRepeatDelay))
            {
                return;
            }

            _moveRepeatTimer = 0f;
            _moveRepeated = true;
            Shift(_moveDirection);
        }

        private void HandleSoftDropInput()
        {
            if (!Input.GetKey(KeyCode.DownArrow) && !Input.GetKey(KeyCode.S))
            {
                _softDropTimer = 0f;
                return;
            }

            _softDropTimer += Time.deltaTime;
            if (_softDropTimer < SoftDropInterval)
            {
                return;
            }

            _softDropTimer = 0f;
            Game.SoftDrop();
        }

        private static bool IsMoveKeyHeld(int direction)
        {
            if (direction < 0)
            {
                return Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A);
            }

            return Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D);
        }

        private void Shift(int direction)
        {
            if (direction < 0)
            {
                Game.MoveLeft();
            }
            else
            {
                Game.MoveRight();
            }
        }

        private void ResetRepeatState()
        {
            _moveDirection = 0;
            _moveRepeated = false;
            _moveRepeatTimer = 0f;
            _softDropTimer = 0f;
        }

        private void Refresh()
        {
            RenderBlocks();
            UpdateHud();
        }

        private void RenderBlocks()
        {
            _usedBlocks = 0;
            TetrisBoard board = Game.Board;
            for (int y = 0; y < board.Height; y++)
            {
                for (int x = 0; x < board.Width; x++)
                {
                    int cell = board.GetCell(x, y);
                    if (cell == 0)
                    {
                        continue;
                    }

                    DrawBlock(x, y, PieceMaterial(cell), false);
                }
            }

            Material current = PieceMaterial((int)Game.CurrentType + 1);
            if (Game.State == TetrisState.Playing || Game.State == TetrisState.Paused)
            {
                int ghostY = Game.GetGhostY();
                if (_showGhost && ghostY != Game.CurrentY)
                {
                    DrawPiece(Game.CurrentType, Game.CurrentRotation, Game.CurrentX, ghostY, _ghostMaterial, true);
                }

                DrawPiece(Game.CurrentType, Game.CurrentRotation, Game.CurrentX, Game.CurrentY, current);
            }

            for (int i = _usedBlocks; i < _pool.Count; i++)
            {
                if (_pool[i].activeSelf)
                {
                    _pool[i].SetActive(false);
                }
            }
        }

        private void DrawPiece(TetrominoType type, int rotation, int originX, int originY, Material material, bool tint = false)
        {
            GridPoint[] cells = TetrominoTable.Cells(type, rotation);
            for (int i = 0; i < cells.Length; i++)
            {
                DrawBlock(originX + cells[i].X, originY + cells[i].Y, material, tint);
            }
        }

        private void DrawBlock(int x, int y, Material material, bool tint = false)
        {
            GameObject block = RentBlock();
            if (block == null)
            {
                return;
            }

            Transform blockTransform = block.transform;
            blockTransform.localPosition = new Vector3((x + 0.5f) * _cellSize, (y + 0.5f) * _cellSize, 0f);
            blockTransform.localRotation = Quaternion.identity;
            blockTransform.localScale = Vector3.one * (_cellSize * _blockScale);

            MeshRenderer blockRenderer = _poolRenderers[_usedBlocks - 1];
            if (blockRenderer != null && material != null)
            {
                blockRenderer.sharedMaterial = material;
            }

            // 落点提示沿用当前方块的色相，否则白色半透明看起来像一块已经锁定的灰砖。
            if (tint && blockRenderer != null)
            {
                Material pieceMaterial = PieceMaterial((int)Game.CurrentType + 1);
                Color color = pieceMaterial != null && pieceMaterial.HasProperty("_BaseColor")
                    ? pieceMaterial.GetColor("_BaseColor")
                    : Color.white;
                color.a = 0.22f;

                if (_propertyBlock == null)
                {
                    _propertyBlock = new MaterialPropertyBlock();
                }

                blockRenderer.GetPropertyBlock(_propertyBlock);
                _propertyBlock.SetColor(BaseColorId, color);
                blockRenderer.SetPropertyBlock(_propertyBlock);
            }
            else if (blockRenderer != null)
            {
                blockRenderer.SetPropertyBlock(null);
            }
        }

        private GameObject RentBlock()
        {
            if (_usedBlocks < _pool.Count)
            {
                GameObject reused = _pool[_usedBlocks];
                _usedBlocks++;
                if (!reused.activeSelf)
                {
                    reused.SetActive(true);
                }

                return reused;
            }

            if (_blockPrefab == null)
            {
                return null;
            }

            Transform parent = _blockRoot != null ? _blockRoot : transform;
            GameObject block = Instantiate(_blockPrefab, parent);
            block.name = "Block_" + _pool.Count;
            _pool.Add(block);
            _poolRenderers.Add(block.GetComponent<MeshRenderer>());
            _usedBlocks = _pool.Count;
            return block;
        }

        private Material PieceMaterial(int cellMark)
        {
            if (_pieceMaterials == null || _pieceMaterials.Length == 0)
            {
                return null;
            }

            int index = Mathf.Abs(cellMark - 1) % _pieceMaterials.Length;
            return _pieceMaterials[index];
        }

        private void UpdateHud()
        {
            if (_scoreText != null)
            {
                _scoreText.text = "SCORE  " + Game.Score;
            }

            if (_levelText != null)
            {
                _levelText.text = "LEVEL  " + Game.Level;
            }

            if (_linesText != null)
            {
                _linesText.text = "LINES  " + Game.Lines;
            }

            if (_nextText != null)
            {
                _nextText.text = "NEXT  " + Game.NextType;
            }

            if (_stateText != null)
            {
                switch (Game.State)
                {
                    case TetrisState.Paused:
                        _stateText.text = "PAUSED - PRESS P";
                        break;
                    case TetrisState.GameOver:
                        _stateText.text = "GAME OVER - PRESS R";
                        break;
                    default:
                        _stateText.text = string.Empty;
                        break;
                }
            }
        }
    }
}
