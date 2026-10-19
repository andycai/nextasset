using System.Collections;
using UnityEngine;
using NextAsset.Loading;

public class SceneHome : MonoBehaviour
{
    public GameObject CanvasDesktop;

    private AssetHandle _windowHandle;

    private IEnumerator Start()
    {
        // Load home window.
        _windowHandle = GameManager.Instance.GamePackage.LoadAssetAsync("UIHome", typeof(GameObject), 100);
        while (!_windowHandle.IsDone)
            yield return null;

        if (_windowHandle.IsSucceeded)
        {
            _windowHandle.Instantiate(CanvasDesktop.transform, false);
        }

        // Release unused assets after changing scenes.
        GameManager.Instance.GamePackage.ForceUnloadUnused();
    }

    private void OnDestroy()
    {
        // Release asset handle.
        if (_windowHandle != null)
        {
            _windowHandle.Release();
            _windowHandle = null;
        }
    }
}
