using System;
using UnityEngine;
using UniFramework.Machine;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Manifest;

internal class FsmCreateDownloader : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Creating resource downloader.");
        CreateDownloader();
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }

    void CreateDownloader()
    {
        var manifest = (PackageManifest)_machine.GetBlackboardValue("Manifest");
        var service = (RemoteService)_machine.GetBlackboardValue("RemoteService");
        var backend = (IDownloadBackend)_machine.GetBlackboardValue("DownloadBackend");
        var set = (FileAccessSet)_machine.GetBlackboardValue("FileAccessSet");

        var downloader = DownloaderOperation.FromTags(
            manifest, Array.Empty<string>(), service, DownloadSettings.Default, backend, set.Writable);
        _machine.SetBlackboardValue("Downloader", downloader);

        if (downloader.Tasks.Count == 0)
        {
            Debug.Log("No download files were found.");
            _machine.ChangeState<FsmStartGame>();
        }
        else
        {
            // Suspend the patch workflow after update files are found.
            // Developers should check available disk space before downloading.
            int totalDownloadCount = downloader.Statistics.TotalCount;
            long totalDownloadBytes = downloader.Statistics.TotalBytes;
            PatchFoundUpdateFilesEvent.SendEventMessage(totalDownloadCount, totalDownloadBytes);
        }
    }
}
