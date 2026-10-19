using System.Collections;
using UnityEngine;
using NextAsset.Loading;

internal class SceneBattle : MonoBehaviour
{
    public GameObject CanvasDesktop;

    private AssetHandle _windowHandle;
    private AssetHandle _musicHandle;
    private BattleRoom _battleRoom;

    private IEnumerator Start()
    {
        // Load battle window.
        _windowHandle = GameManager.Instance.GamePackage.LoadAssetAsync("UIBattle", typeof(GameObject), 100);
        while (!_windowHandle.IsDone)
            yield return null;

        if (_windowHandle.IsSucceeded)
        {
            _windowHandle.Instantiate(CanvasDesktop.transform, false);
        }

        // Load background music.
        _musicHandle = GameManager.Instance.GamePackage.LoadAssetAsync("music_background", typeof(AudioClip), 100);
        while (!_musicHandle.IsDone)
            yield return null;

        // Play background music.
        if (_musicHandle.IsSucceeded)
        {
            var audioSource = this.gameObject.AddComponent<AudioSource>();
            audioSource.loop = true;
            audioSource.clip = _musicHandle.Asset as AudioClip;
            audioSource.Play();
        }

        // Release unused assets after changing scenes.
        GameManager.Instance.GamePackage.ForceUnloadUnused();

        _battleRoom = new BattleRoom();
        _battleRoom.InitRoom();
    }
    private void OnDestroy()
    {
        // Release asset handle.
        if (_windowHandle != null)
        {
            _windowHandle.Release();
            _windowHandle = null;
        }

        // Release asset handle.
        if (_musicHandle != null)
        {
            _musicHandle.Release();
            _musicHandle = null;
        }

        // Release battle room.
        if (_battleRoom != null)
        {
            _battleRoom.DestroyRoom();
            _battleRoom = null;
        }
    }
    private void Update()
    {
        if (_battleRoom != null)
            _battleRoom.UpdateRoom();
    }
}
