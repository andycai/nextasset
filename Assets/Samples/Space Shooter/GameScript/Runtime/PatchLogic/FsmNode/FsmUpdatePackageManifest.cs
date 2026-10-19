using System.Collections;
using UnityEngine;
using UniFramework.Machine;
using NextAsset.Download;
using NextAsset.FileAccess;

internal class FsmUpdatePackageManifest : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Updating package manifest.");
        GameManager.Instance.StartCoroutine(UpdateManifest());
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }

    private IEnumerator UpdateManifest()
    {
        var packageName = (string)_machine.GetBlackboardValue("PackageName");
        var packageVersion = (string)_machine.GetBlackboardValue("PackageVersion");
        var service = (RemoteService)_machine.GetBlackboardValue("RemoteService");
        var backend = (IDownloadBackend)_machine.GetBlackboardValue("DownloadBackend");
        var set = (FileAccessSet)_machine.GetBlackboardValue("FileAccessSet");

        var operation = new UpdateManifestOperation(service, packageVersion, backend, set.Writable);
        operation.Begin();
        while (!operation.IsDone)
        {
            operation.Tick();
            yield return null;
        }

        if (!operation.IsSucceeded)
        {
            Debug.LogWarning(operation.Error);
            PatchPackageManifestUpdateFailedEvent.SendEventMessage();
            yield break;
        }

        // The manifest is validated and persisted by the primitive; create the package against it.
        GamePackageBuilder.CreateOnlinePackage(packageName, operation.Manifest, set);
        _machine.SetBlackboardValue("Manifest", operation.Manifest);
        _machine.ChangeState<FsmCreateDownloader>();
    }
}
