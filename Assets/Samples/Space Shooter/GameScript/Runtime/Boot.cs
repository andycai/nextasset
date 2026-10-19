using UnityEngine;
using UniFramework.Event;
using NextAsset.Loading;

public class Boot : MonoBehaviour
{
    /// <summary>
    /// Resource system play mode.
    /// </summary>
    public EPackageMode PlayMode = EPackageMode.EditorSimulation;

    void Awake()
    {
        Debug.Log($"Resource system play mode: {PlayMode}.");
        Application.targetFrameRate = 60;
        Application.runInBackground = true;
        DontDestroyOnLoad(this.gameObject);
    }
    void Start()
    {
        // Game manager.
        GameManager.Instance.SetBehaviour(this);

        // Initialize event system.
        UniEvent.Initalize();

        // Load patch window.
        var go = Resources.Load<GameObject>("PatchWindow");
        GameObject.Instantiate(go);

        // Start patch workflow.
        PatchManager.Create("DefaultPackage", PlayMode);
        PatchManager.Start();
    }
    private void Update()
    {
        PatchManager.Update();
    }
}
