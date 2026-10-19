# MEMORY

> Agent 运行记忆：环境事实、工具怪癖与 workaround、跨会话工作约定、项目配置事实。条目格式「- **主题：** 内容」，无日期来源；接近预算时当轮合并相近条目。

- **交互确认门：** `run_code` 内调用 `ask_user_question` 会占用该次程序的时间预算，用户未在默认 120s 内应答即整段程序超时失败（`mozi-commit` 的确认门曾因此空等）；需要人应答时显式传入更大的 `timeoutMs`，超时后按用户原始指令的默认解释继续并说明。
- **子代理并行派遣不可用：** 本机 pi-subagents 的 workflow 子代理启动一律失败（`Background children require the host npm package (@earendil-works/pi-coding-agent) with its dependencies; ... does not provide @earendil-works/pi-agent-core/node、chord、chord/context`），失败发生在派发阶段且无子会话文件可恢复 -> 需要并行审查时改为单上下文直接审查；不重复重试同一协议、也不擅自改用交互式宿主或外部 CLI（需用户批准）。
- **Unity 批处理入口：** 本机 Unity 2022.3.60f1 位于 `/Applications/Unity/Unity.app/Contents/MacOS/Unity`；`-batchmode -nographics -projectPath <项目> -executeMethod <类.方法> -logFile <日志> -quit` 可跑编辑器方法（用于生成产物/转换资产），`-runTests -testPlatform EditMode|PlayMode -testResults <xml>` 用于测试且**不加** `-quit`；编译错误时进程以非零退出并在日志里以 `error CS` 出现，需逐条 grep 日志而不是只看退出码。
