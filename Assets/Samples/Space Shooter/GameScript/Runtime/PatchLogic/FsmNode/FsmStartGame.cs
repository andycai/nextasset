using UniFramework.Machine;
using NextAsset.Loading;

internal class FsmStartGame : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Starting game.");

        // Set default package.
        var packageName = (string)_machine.GetBlackboardValue("PackageName");
        GameManager.Instance.SetGamePackage(NextAssetSystem.GetPackage(packageName));

        // Change to home scene.
        SceneChangeToHomeEvent.SendEventMessage();
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }
}
