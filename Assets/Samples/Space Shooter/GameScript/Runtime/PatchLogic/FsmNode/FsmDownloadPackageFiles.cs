using System.Collections;
using UniFramework.Machine;
using NextAsset.Download;

internal class FsmDownloadPackageFiles : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Downloading resource files.");
        GameManager.Instance.StartCoroutine(StartDownload());
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }

    private IEnumerator StartDownload()
    {
        var downloader = (DownloaderOperation)_machine.GetBlackboardValue("Downloader");
        downloader.Begin();

        int lastCompleted = -1;
        while (!downloader.IsDone)
        {
            downloader.Tick();

            DownloadStatistics statistics = downloader.Statistics;
            if (statistics.CompletedCount != lastCompleted)
            {
                lastCompleted = statistics.CompletedCount;
                PatchDownloadUpdatedEvent.SendEventMessage(
                    statistics.TotalCount, statistics.CompletedCount, statistics.TotalBytes, statistics.CompletedBytes);
            }

            yield return null;
        }

        // Check download result.
        if (!downloader.IsSucceeded)
        {
            var failed = downloader.Statistics.FailedBundles;
            PatchWebFileDownloadFailedEvent.SendEventMessage(
                failed.Count > 0 ? failed[0] : string.Empty, downloader.Error);
            yield break;
        }

        _machine.ChangeState<FsmDownloadPackageOver>();
    }
}
