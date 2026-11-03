# MEMORY

> Agent 运行记忆：环境事实、工具怪癖与跨会话工作约定。本文件由目标项目拥有，`copy` 只写一次。

## 写什么

一行一条 `- **主题：** 内容`；只写源码、配置与文档里读不到的事实——必须设置的路径与版本号、环境变量名（不写值）、工具怪癖（`X 会怎样 -> 改用 Y`）、跨会话约定（这个项目里谁跑测试、提交前必须做什么）。

## 不写什么

需要事件叙事的教训（`现象 -> 正确做法`）归 [`LESSONS.md`](LESSONS.md)；方案权衡归 Agent Note；沟通人格与偏好归 [`USER.md`](USER.md)。同一个事实只落一处，冲突时以更具体的文件为准。

## 记忆

> 你自己的条目写在下面。

- **交互确认门：** `run_code` 内调用 `ask_user_question` 会占用该次程序的时间预算，用户未在默认 120s 内应答即整段程序超时失败（`mozi-commit` 的确认门曾因此空等）；需要人应答时显式传入更大的 `timeoutMs`，超时后按用户原始指令的默认解释继续并说明。
- **子代理并行派遣不可用：** 本机 pi-subagents 的 workflow 子代理启动一律失败（`Background children require the host npm package (@earendil-works/pi-coding-agent) with its dependencies; ... does not provide @earendil-works/pi-agent-core/node、chord、chord/context`），失败发生在派发阶段且无子会话文件可恢复 -> 需要并行审查时改为单上下文直接审查；不重复重试同一协议、也不擅自改用交互式宿主或外部 CLI（需用户批准）。
- **Unity 生成的 csproj 不含后加入的包：** `NextAsset.*.csproj` 是 Unity 生成物，只含生成时刻已存在的 asmdef；新加入的本地包（`Packages/` 内或经 `file:` 引用的外部目录）在 Unity 下次重新生成前不在其中，于是 LSP/pi-lens 会把包内所有跨程序集引用报成 `CS0246`/`CS0103`/`CS1061`，整包看起来编译失败 -> 以 `-batchmode` 编译日志里的 `error CS` 为唯一权威结论，判据是 `grep -c "/unipackages/com.unity.pipeline" <对应>.csproj` 为 0 即属此类误报（该包已加入后此值非 0，改用当前目标包名比对路径），不要据此改包源码。
- **Unity 批处理入口：** 本机 Unity 2022.3.60f1 位于 `/Applications/Unity/Unity.app/Contents/MacOS/Unity`；`-batchmode -nographics -projectPath <项目> -executeMethod <类.方法> -logFile <日志> -quit` 可跑编辑器方法（用于生成产物/转换资产），`-runTests -testPlatform EditMode|PlayMode -testResults <xml>` 用于测试且**不加** `-quit`；编译错误时进程以非零退出并在日志里以 `error CS` 出现，需逐条 grep 日志而不是只看退出码。
- **URP 工程导入内置管线 FBX 会多出一份 `Materials/`：** 模型导入器默认 `importMaterials: 1` 会按 URP 重新生成材质，收集器按文件名寻址时两处同名资源直接判冲突 -> 导入前把 `*.FBX.meta` 的 `importMaterials` 置 0，删副本目录时连 `.meta` 一起删（只删目录会留下悬空 GUID 引用）。
- **`SceneManager.LoadSceneAsync` 仅 play mode 可用：** 编辑器批处理（`-executeMethod`）里走到场景加载会抛 `InvalidOperationException` -> 编辑态只验证清单里的场景路径可被 `AssetDatabase` 打开，真实场景加载与卸载放进 PlayMode 测试；不要用 `EditorSceneManager` 替代运行时路径。
- **样例资产生成器放在 `Assets/` 内的 Editor 程序集：** 早先按 Pipeline 文档放在 `Assets/` 外的 `AgentScripts/`，结果它不属于任何 csproj，C# LSP 把每个项目类型都报成 `CS0246` 并直接阻塞编辑 -> 生成器改放 `<样例>/Editor/` 并配一个 `includePlatforms: ["Editor"]` 的 asmdef，既让 Unity 真正编译也让 LSP 能解析；`Assets/` 外只留给一次性的临时脚本。
- **新增或删除 C# 文件后 LSP 会报幽灵错误（含只对新文件生效的情形）：** 文件已不在磁盘、csproj 也不再列出，LSP 仍会报 `CS0101 already contains a definition` 和 `CS0246` -> 判据改为 `dotnet build <对应>.csproj` 的 error 数以及 `unity command script recompile_status` 的 `failed`，不要为了消除幽灵报错去改代码。同一 `using` 行同时被判「命名空间不存在」（CS0234）与「多余」（CS8019）即可确认是伪影；同目录既有文件也会报同类提示，不要再往下追。
- **编辑器脚本工具的真实命令名：** 早期文档里的 `run_script` / `recompile` / `set_autotick` / `editor_play` 在本机 Pipeline 里已分别落到 `script run`、`script recompile`、`gameobject`/`editor.playmode …`，旧名会返回 `Command Not Found` 并附新名 -> 先跑 `unity command --query <词>` 确认再调用；`test run --mode playmode` 还必须带 `--async_tests true` 否则提示同步请求会被域重载掐断。
