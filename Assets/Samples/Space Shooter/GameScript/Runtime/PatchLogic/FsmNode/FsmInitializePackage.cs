using System.Collections;
using UnityEngine;
using UniFramework.Machine;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Loading;

internal class FsmInitializePackage : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Initializing package.");
        GameManager.Instance.StartCoroutine(InitPackage());
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }

    private IEnumerator InitPackage()
    {
        var playMode = (EPackageMode)_machine.GetBlackboardValue("PlayMode");
        var packageName = (string)_machine.GetBlackboardValue("PackageName");

        // Recreate the package when it already exists.
        if (NextAssetSystem.GetPackage(packageName) != null)
            NextAssetSystem.DestroyPackage(packageName);

        // Editor simulation mode: collect the project and load through the editor asset engine.
        if (playMode == EPackageMode.EditorSimulation)
        {
            if (!GamePackageBuilder.TryCreateEditorSimulationPackage(packageName, out _, out string error))
            {
                Debug.LogWarning(error);
                PatchInitializeFailedEvent.SendEventMessage();
                yield break;
            }

            _machine.ChangeState<FsmStartGame>();
            yield break;
        }

        // Offline play mode: read the manifest from the builtin source.
        if (playMode == EPackageMode.Offline)
        {
            if (!GamePackageBuilder.TryCreateOfflinePackage(packageName, out _, out string error))
            {
                Debug.LogWarning(error);
                PatchInitializeFailedEvent.SendEventMessage();
                yield break;
            }

            _machine.ChangeState<FsmStartGame>();
            yield break;
        }

        // Online play mode: assemble builtin + sandbox sources and request the remote version.
        string baseUrl = GetHostServerURL();
        var backend = new UnityWebDownloadBackend();
        var service = new RemoteService(baseUrl, packageName);
        FileAccessSet set = GamePackageBuilder.CreateOnlineFileAccess(packageName);
        _machine.SetBlackboardValue("RemoteService", service);
        _machine.SetBlackboardValue("DownloadBackend", backend);
        _machine.SetBlackboardValue("FileAccessSet", set);
        _machine.ChangeState<FsmRequestPackageVersion>();
        yield break;
    }

    /// <summary>
    /// Gets the resource server URL.
    /// </summary>
    private string GetHostServerURL()
    {
        //string hostServerIP = "http://10.0.2.2"; // Android emulator address.
        string hostServerIP = "http://127.0.0.1";
        string appVersion = "v1.0";

#if UNITY_EDITOR
        if (UnityEditor.EditorUserBuildSettings.activeBuildTarget == UnityEditor.BuildTarget.Android)
            return $"{hostServerIP}/CDN/Android/{appVersion}";
        else if (UnityEditor.EditorUserBuildSettings.activeBuildTarget == UnityEditor.BuildTarget.iOS)
            return $"{hostServerIP}/CDN/IPhone/{appVersion}";
        else if (UnityEditor.EditorUserBuildSettings.activeBuildTarget == UnityEditor.BuildTarget.WebGL)
            return $"{hostServerIP}/CDN/WebGL/{appVersion}";
        else
            return $"{hostServerIP}/CDN/PC/{appVersion}";
#else
        if (Application.platform == RuntimePlatform.Android)
            return $"{hostServerIP}/CDN/Android/{appVersion}";
        else if (Application.platform == RuntimePlatform.IPhonePlayer)
            return $"{hostServerIP}/CDN/IPhone/{appVersion}";
        else if (Application.platform == RuntimePlatform.WebGLPlayer)
            return $"{hostServerIP}/CDN/WebGL/{appVersion}";
        else
            return $"{hostServerIP}/CDN/PC/{appVersion}";
#endif
    }
}
