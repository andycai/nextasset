using System.Collections;
using UnityEngine;
using UniFramework.Machine;
using NextAsset.Download;

internal class FsmRequestPackageVersion : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Requesting package version.");
        GameManager.Instance.StartCoroutine(UpdatePackageVersion());
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }

    private IEnumerator UpdatePackageVersion()
    {
        var service = (RemoteService)_machine.GetBlackboardValue("RemoteService");
        var backend = (IDownloadBackend)_machine.GetBlackboardValue("DownloadBackend");

        var operation = new RemoteVersionOperation(service, backend);
        operation.Begin();
        while (!operation.IsDone)
        {
            operation.Tick();
            yield return null;
        }

        if (!operation.IsSucceeded)
        {
            Debug.LogWarning(operation.Error);
            PatchPackageVersionRequestFailedEvent.SendEventMessage();
        }
        else
        {
            Debug.Log($"Package version requested: '{operation.Version}'.");
            _machine.SetBlackboardValue("PackageVersion", operation.Version);
            _machine.ChangeState<FsmUpdatePackageManifest>();
        }
    }
}
