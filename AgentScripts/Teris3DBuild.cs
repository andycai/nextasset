using System.Text;
using Teris3D;
using Teris3D.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 注：本文件位于 Assets/ 之外（Pipeline 推荐的 builder 位置），不属于任何 csproj，
// 因此 IDE / LSP 会把所有项目类型判成 CS0246。权威判据是
// unity command script run --file AgentScripts/Teris3DBuild.cs --entry Teris3DBuild.All --dry_run true。

/// <summary>
/// teris3d 样例的资产生成器。Unity 里的材质、Prefab、场景属于序列化内容，必须由编辑器生成，
/// 所以这里用 Pipeline 的 script run 跑：
///   unity command script run --file AgentScripts/Teris3DBuild.cs --entry Teris3DBuild.All
/// 材质与 Prefab 就地更新；场景整体重建，因此每次运行都会重写 Teris3D.unity（对象 fileID 由 Unity
/// 重新分配），只在改了布局之后才需重跑。
/// </summary>
public static class Teris3DBuild
{
    private const string Root = "Assets/Samples/teris3d";
    private const string MaterialFolder = Root + "/Art/Materials";
    private const string PrefabFolder = Root + "/Art/Prefabs";
    private const string SceneFolder = Root + "/Scenes";
    private const string BlockPrefabPath = PrefabFolder + "/Block.prefab";
    private const string ScenePath = SceneFolder + "/Teris3D.unity";

    private const int BoardWidth = TetrisGame.DefaultWidth;
    private const int BoardHeight = TetrisGame.DefaultHeight;

    /// <summary>按 TetrominoType 的顺序排列。</summary>
    private static readonly string[] PieceNames = { "PieceI", "PieceO", "PieceT", "PieceS", "PieceZ", "PieceJ", "PieceL" };

    private static readonly Color[] PieceColors =
    {
        new Color(0.20f, 0.82f, 0.95f),
        new Color(0.98f, 0.82f, 0.25f),
        new Color(0.65f, 0.35f, 0.95f),
        new Color(0.35f, 0.85f, 0.45f),
        new Color(0.92f, 0.33f, 0.33f),
        new Color(0.32f, 0.50f, 0.95f),
        new Color(0.98f, 0.60f, 0.22f),
    };

    public static string All()
    {        EnsureFolder(MaterialFolder);
        EnsureFolder(PrefabFolder);
        EnsureFolder(SceneFolder);

        Material[] pieceMaterials = CreatePieceMaterials();
        Material ghostMaterial = CreateGhostMaterial(MaterialFolder + "/Ghost.mat");
        Material wallMaterial = CreateLitMaterial(MaterialFolder + "/Well.mat", new Color(0.10f, 0.12f, 0.18f), 0.15f, 0.05f);
        GameObject blockPrefab = CreateBlockPrefab(pieceMaterials[0]);

        CreateScene(blockPrefab, pieceMaterials, ghostMaterial, wallMaterial);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return "teris3d 资产已生成: " + ScenePath;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder))
        {
            return;
        }

        int split = folder.LastIndexOf('/');
        string parent = folder.Substring(0, split);
        string name = folder.Substring(split + 1);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }

    private static Material[] CreatePieceMaterials()
    {
        var materials = new Material[PieceColors.Length];
        for (int i = 0; i < PieceColors.Length; i++)
        {
            materials[i] = CreateLitMaterial(MaterialFolder + "/" + PieceNames[i] + ".mat", PieceColors[i], 0.35f, 0.10f);
        }

        return materials;
    }

    private static Material CreateLitMaterial(string path, Color color, float smoothness, float metallic)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }

        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material CreateGhostMaterial(string path)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }

        material.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.22f));
        material.SetFloat("_Smoothness", 0.6f);
        material.SetFloat("_Metallic", 0f);

        // URP Lit 的透明模式：Surface=Transparent、Blend=Alpha，并关掉深度写入。
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_ALPHATEST_ON");
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static GameObject CreateBlockPrefab(Material material)
    {
        GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        temp.name = "Block";
        Object.DestroyImmediate(temp.GetComponent<Collider>());
        temp.GetComponent<MeshRenderer>().sharedMaterial = material;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, BlockPrefabPath);
        Object.DestroyImmediate(temp);
        return prefab;
    }

    private static void CreateScene(
        GameObject blockPrefab,
        Material[] pieceMaterials,
        Material ghostMaterial,
        Material wallMaterial)
    {
        Scene previousActive = SceneManager.GetActiveScene();
        Scene scene;
        bool created = !SceneManager.GetSceneByPath(ScenePath).IsValid();

        if (created)
        {
            // Unity 不允许在未保存的未命名场景旁附加新建场景。把它落到 Temp/ 下只是补一个路径，
            // 场景内容与打开的窗口都不变，也不产生 Assets 下的新资产。
            if (previousActive.IsValid() && string.IsNullOrEmpty(previousActive.path))
            {
                EditorSceneManager.SaveScene(previousActive, "Temp/Teris3DScratch.unity");
            }

            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        }
        else
        {
            scene = SceneManager.GetSceneByPath(ScenePath);

            // 场景内容完全由本脚本生成，重建前先清空。对象会被重建成新的实例，
            // 所以落盘后的 fileID 每次都不一样——重跑只应发生在布局改动之后。
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Object.DestroyImmediate(root);
            }
        }

        EditorSceneManager.SetActiveScene(scene);
        Camera camera = BuildCamera();
        BuildLight();
        Transform blocksRoot = BuildWell(wallMaterial);
        Text scoreText;
        Text levelText;
        Text linesText;
        Text nextText;
        Text stateText;
        BuildHud(out scoreText, out levelText, out linesText, out nextText, out stateText);

        var gameObject = new GameObject("Game");
        var game = gameObject.AddComponent<Teris3DGame>();
        WireGame(game, blockPrefab, blocksRoot, pieceMaterials, ghostMaterial, scoreText, levelText, linesText, nextText, stateText);
        WireFramer(camera, BoardWidth, BoardHeight);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        if (created)
        {
            EditorSceneManager.CloseScene(scene, true);
        }

        if (previousActive.IsValid() && previousActive.isLoaded)
        {
            EditorSceneManager.SetActiveScene(previousActive);
        }
    }

    private static Camera BuildCamera()
    {
        var cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";

        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
        camera.fieldOfView = 50f;
        camera.nearClipPlane = 0.3f;
        camera.farClipPlane = 300f;
        cameraObject.AddComponent<AudioListener>();
        return camera;
    }

    private static void WireFramer(Camera camera, int boardWidth, int boardHeight)
    {
        var framer = camera.gameObject.AddComponent<Teris3DCameraFramer>();
        var serialized = new SerializedObject(framer);
        serialized.FindProperty("_boardWidth").floatValue = boardWidth;
        serialized.FindProperty("_boardHeight").floatValue = boardHeight;
        serialized.FindProperty("_sideMargin").floatValue = 3.6f;
        serialized.FindProperty("_verticalMargin").floatValue = 1.6f;
        serialized.FindProperty("_pitch").floatValue = 14f;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void BuildLight()
    {
        var keyObject = new GameObject("Key Light");
        keyObject.transform.position = new Vector3(-6f, 16f, -10f);
        keyObject.transform.LookAt(new Vector3(BoardWidth * 0.5f, BoardHeight * 0.5f, 0f));
        var key = keyObject.AddComponent<Light>();
        key.type = LightType.Directional;
        key.color = new Color(1f, 0.97f, 0.9f);
        key.intensity = 1.25f;
        key.shadows = LightShadows.Soft;

        var fillObject = new GameObject("Fill Light");
        fillObject.transform.rotation = Quaternion.Euler(25f, 150f, 0f);
        var fill = fillObject.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.color = new Color(0.55f, 0.70f, 1f);
        fill.intensity = 0.35f;
        fill.shadows = LightShadows.None;
    }

    private static Transform BuildWell(Material wallMaterial)
    {
        var well = new GameObject("Well").transform;
        CreateBlock("Back Wall", well, new Vector3(BoardWidth * 0.5f, BoardHeight * 0.5f, 0.75f), new Vector3(BoardWidth + 1.2f, BoardHeight + 1.2f, 0.4f), wallMaterial);
        CreateBlock("Floor", well, new Vector3(BoardWidth * 0.5f, -0.3f, 0.3f), new Vector3(BoardWidth + 1.2f, 0.6f, 1.5f), wallMaterial);
        CreateBlock("Left Wall", well, new Vector3(-0.35f, BoardHeight * 0.5f, 0.3f), new Vector3(0.5f, BoardHeight + 1.2f, 1.5f), wallMaterial);
        CreateBlock("Right Wall", well, new Vector3(BoardWidth + 0.35f, BoardHeight * 0.5f, 0.3f), new Vector3(0.5f, BoardHeight + 1.2f, 1.5f), wallMaterial);

        // 背墙上的淡格子让落点更容易判断；没有网格时 3D 方块很难对列。
        Material gridMaterial = CreateLitMaterial(MaterialFolder + "/Grid.mat", new Color(0.28f, 0.33f, 0.42f), 0.1f, 0f);
        var grid = new GameObject("Grid").transform;
        grid.SetParent(well, false);
        for (int x = 1; x < BoardWidth; x++)
        {
            CreateBlock("Grid V " + x, grid, new Vector3(x, BoardHeight * 0.5f, 0.52f), new Vector3(0.035f, BoardHeight, 0.04f), gridMaterial);
        }

        for (int y = 1; y < BoardHeight; y++)
        {
            CreateBlock("Grid H " + y, grid, new Vector3(BoardWidth * 0.5f, y, 0.52f), new Vector3(BoardWidth, 0.035f, 0.04f), gridMaterial);
        }

        var blocks = new GameObject("Blocks").transform;
        blocks.position = Vector3.zero;
        return blocks;
    }

    private static void CreateBlock(string name, Transform parent, Vector3 position, Vector3 scale, Material material)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = name;
        Object.DestroyImmediate(block.GetComponent<Collider>());
        block.transform.SetParent(parent, false);
        block.transform.localPosition = position;
        block.transform.localScale = scale;
        block.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    private static void BuildHud(
        out Text scoreText,
        out Text levelText,
        out Text linesText,
        out Text nextText,
        out Text stateText)
    {
        var canvasObject = new GameObject("HUD", typeof(RectTransform));
        var canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        var panel = new GameObject("Panel", typeof(RectTransform));
        panel.transform.SetParent(canvasObject.transform, false);
        var panelImage = panel.AddComponent<Image>();
        panelImage.color = new Color(0f, 0f, 0f, 0.35f);
        var panelRect = panelImage.rectTransform;
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(0f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(40f, -40f);
        panelRect.sizeDelta = new Vector2(330f, 250f);

        scoreText = CreateText(canvasObject.transform, "Score", "SCORE  0", font, 34, new Vector2(64f, -56f), new Vector2(260f, 40f));
        levelText = CreateText(canvasObject.transform, "Level", "LEVEL  1", font, 34, new Vector2(64f, -104f), new Vector2(260f, 40f));
        linesText = CreateText(canvasObject.transform, "Lines", "LINES  0", font, 34, new Vector2(64f, -152f), new Vector2(260f, 40f));
        nextText = CreateText(canvasObject.transform, "Next", "NEXT  T", font, 34, new Vector2(64f, -200f), new Vector2(260f, 40f));

        stateText = CreateText(canvasObject.transform, "State", string.Empty, font, 56, Vector2.zero, new Vector2(1200f, 110f), TextAnchor.MiddleCenter);
        RectTransform stateRect = stateText.rectTransform;
        stateRect.anchorMin = new Vector2(0.5f, 0.5f);
        stateRect.anchorMax = new Vector2(0.5f, 0.5f);
        stateRect.pivot = new Vector2(0.5f, 0.5f);
        stateText.color = new Color(1f, 0.86f, 0.35f);

        Text helpText = CreateText(
            canvasObject.transform,
            "Help",
            "ARROWS / A D  MOVE      UP / W / X  ROTATE      Z  ROTATE CCW\nDOWN / S  SOFT DROP      SPACE  HARD DROP      P  PAUSE      R  RESTART",
            font,
            24,
            Vector2.zero,
            new Vector2(1400f, 70f),
            TextAnchor.MiddleCenter);
        RectTransform helpRect = helpText.rectTransform;
        helpRect.anchorMin = new Vector2(0.5f, 0f);
        helpRect.anchorMax = new Vector2(0.5f, 0f);
        helpRect.pivot = new Vector2(0.5f, 0f);
        helpRect.anchoredPosition = new Vector2(0f, 60f);
        helpText.color = new Color(0.75f, 0.80f, 0.90f, 0.85f);
    }

    private static Text CreateText(
        Transform parent,
        string name,
        string content,
        Font font,
        int fontSize,
        Vector2 anchoredPosition,
        Vector2 size,
        TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        var textObject = new GameObject(name, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);

        var text = textObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.text = content;
        text.alignment = alignment;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        return text;
    }

    private static void WireGame(
        Teris3DGame game,
        GameObject blockPrefab,
        Transform blocksRoot,
        Material[] pieceMaterials,
        Material ghostMaterial,
        Text scoreText,
        Text levelText,
        Text linesText,
        Text nextText,
        Text stateText)
    {
        var serialized = new SerializedObject(game);
        serialized.FindProperty("_blockPrefab").objectReferenceValue = blockPrefab;
        serialized.FindProperty("_blockRoot").objectReferenceValue = blocksRoot;

        SerializedProperty materials = serialized.FindProperty("_pieceMaterials");
        materials.arraySize = pieceMaterials.Length;
        for (int i = 0; i < pieceMaterials.Length; i++)
        {
            materials.GetArrayElementAtIndex(i).objectReferenceValue = pieceMaterials[i];
        }

        serialized.FindProperty("_ghostMaterial").objectReferenceValue = ghostMaterial;
        serialized.FindProperty("_cellSize").floatValue = 1f;
        serialized.FindProperty("_blockScale").floatValue = 0.94f;
        serialized.FindProperty("_showGhost").boolValue = true;
        serialized.FindProperty("_boardWidth").intValue = BoardWidth;
        serialized.FindProperty("_boardHeight").intValue = BoardHeight;
        serialized.FindProperty("_scoreText").objectReferenceValue = scoreText;
        serialized.FindProperty("_levelText").objectReferenceValue = levelText;
        serialized.FindProperty("_linesText").objectReferenceValue = linesText;
        serialized.FindProperty("_nextText").objectReferenceValue = nextText;
        serialized.FindProperty("_stateText").objectReferenceValue = stateText;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
