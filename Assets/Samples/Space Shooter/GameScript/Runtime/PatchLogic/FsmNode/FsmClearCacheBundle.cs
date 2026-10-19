using UniFramework.Machine;

internal class FsmClearCacheBundle : IStateNode
{
    private StateMachine _machine;

    void IStateNode.OnCreate(StateMachine machine)
    {
        _machine = machine;
    }
    void IStateNode.OnEnter()
    {
        PatchStepChangedEvent.SendEventMessage("Clearing unused cache files.");

        // NextAsset does not expose an unused bundle file cleanup entry; the step only advances the workflow.
        _machine.ChangeState<FsmStartGame>();
    }
    void IStateNode.OnUpdate()
    {
    }
    void IStateNode.OnExit()
    {
    }
}
