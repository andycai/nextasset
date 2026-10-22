# 任务包：nextasset-loading-runtime

## 身份与位置
- plan: `nextasset-loading-runtime`（plan_version = 2）
- base_commit: `c8f87e7bf94f45c265266f05519514239568d4db`
- 依赖前提：nextasset-foundation、nextasset-manifest、nextasset-file-access、nextasset-build-toolchain 已集成
- 工作区（隔离 worktree，只在其中改动）: `/Users/andy/Workspace/github/andycai/nextasset/.worktrees/na-s5-loading-runtime`
- 分支: `na/s5-loading-runtime`
- 计划: `.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-plan.md`（12 个任务单元，按序执行）
- 设计: `.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-design.md`
- FRD: `.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-frd.md`

以上三个文档路径相对于工作区根。开始前先完整读完设计、计划与 FRD，并读 .mozi/AGENTS.md。

## 执行边界（allowed_paths，来自设计文档，唯一权威）
```
Assets/NextAsset/Runtime/Loading
Assets/NextAsset/Runtime/Package
Assets/NextAsset/Tests/EditMode/Loading
Assets/NextAsset/Tests/PlayMode/Loading
```
禁止改动上述之外的产品文件。允许的例外：Logs/（测试产物）以及本文档末尾要求写出的 BuildResult 文件。不得修改 .mozi/work/artifacts/ 下的 FRD、设计、计划文档。

## 验证命令（来自设计文档；写进 BuildResult 的 command 字段时必须逐字一致，含前后反引号）
1. `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Loading -testResults "$PWD/Logs/loading-editmode.xml" -logFile "$PWD/Logs/loading-editmode.log"`
2. `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform PlayMode -testFilter NextAsset.Loading.Smoke -testResults "$PWD/Logs/loading-playmode.xml" -logFile "$PWD/Logs/loading-playmode.log"`

实际执行时去掉外层反引号。

## Unity 注意事项
- Unity 二进制：/Applications/Unity/Unity.app/Contents/MacOS/Unity。工作区首次运行会先做资源导入，耗时数分钟；不要因为慢而中止。
- 用 -testFilter 时若匹配不到任何测试，Unity 可能仍返回退出码 0。每次运行后必须解析 Logs/*.xml，确认 total 与 passed 数量大于 0 并把数量写进证据；匹配 0 个测试一律按失败处理。
- 测试失败时 Unity 返回非 0 退出码。命令失败必须保留失败输出，不得隐藏。
- 不要并发启动两个 Unity batchmode 进程指向同一工作区。

## TDD 要求（mode = required）
本切片新增用户可观察行为，必须先写会失败的测试。保留红灯证据（失败测试名与失败输出摘要）与实现后的绿灯证据（同一测试通过），两者都写进 BuildResult 的 tdd.red 与 tdd.green。

## 闭环纪律
按计划顺序推进；每个周期：实施一个可观察切片 → 跑针对性命令 → 再跑上面全部验证 → 只读审查本次全部改动（正确性、可读性、架构、安全、性能、验收覆盖、路径边界）→ 修复 P0–P2 后回到验证。周期上限 3，审查发现 P3 只记录不新开周期。
实施报告是未经验证的声明：审查按代码与证据本身判定。审查只读，不改工作树。
若设计或计划自相矛盾，或任务无法在 allowed_paths 内完成，停止并把 status 记为 blocked，写明 blocker，不要擅自偏离设计。

## 提交范围（重要）
- 只提交落在 allowed_paths 内的文件（源码、asmdef、脚本、测试）。
- 不要提交 Unity 生成的 .meta 文件。文件与目录的 .meta 由编排阶段统一生成并提交；worker 提交它们会在集成时产生 GUID 冲突。
- 不要使用 git add -A 或 git add .；逐个列出要提交的路径。
- 提交后自查 git show --stat --name-only HEAD：只应出现 allowed_paths 内的路径。

## 结果要求
1. 把本切片全部改动提交为一个技术 commit（工作区内，分支 `na/s5-loading-runtime`）：`feat(loading): implement package cache, handles and loading api`。不要提交 Logs/、Library/、Temp/、.vscode/。
2. 把 BuildResult 写成严格 JSON（不是 YAML 语法），文件路径：
   `/Users/andy/Workspace/github/andycai/nextasset/.mozi/work/artifacts/nextasset/build-results/nextasset-loading-runtime-build-result.json`
   写到主工作区这个绝对路径（不要写进你的 worktree，也不要提交它）。
3. 回复中给出：commit sha、changed_files 概览、BuildResult 的绝对路径与 status。

### BuildResult JSON 结构（字段名与闭集取值必须一致）
```json
{
  "plan": "nextasset-loading-runtime",
  "plan_version": 2,
  "status": "passed",
  "changed_files": ["Assets/NextAsset/Runtime/Loading/Example.cs"],
  "acceptance": [{"id": "AC-1", "status": "passed", "evidence": "..."}],
  "verification": [{"command": "<上面第 1 条命令逐字复制>", "exit_code": 0, "evidence": "..."}],
  "review": [{"id": "R-1", "severity": "P3", "file": "<path>:12", "summary": "...", "resolved": true}],
  "residual_risks": [],
  "tdd": {"mode": "required", "red": ["..."], "green": ["..."]},
  "loop": {"cycles_used": 1, "max_cycles": 3},
  "deviations": [],
  "blocker": null
}
```
约束（机器校验，逐条核对）：
- status 取值只能是 passed、failed、blocked；plan_version 必须等于 2。
- changed_files 每一项都必须落在上面的 allowed_paths 之内（相对工作区根的 POSIX 路径）。
- verification 必须包含上面全部命令，command 字符串逐字一致（含反引号），exit_code 全部为 0。
- acceptance 必须覆盖设计文档中出现的每一个 AC-* 编号，本切片为 AC-1、AC-2、AC-3、AC-4、AC-5、AC-6、AC-7、AC-8、AC-9、AC-10、AC-11、AC-12、AC-13、AC-14、AC-15、AC-16、AC-17、AC-18、AC-19，每项 status 为 passed。
- tdd.mode = required 且 tdd.red、tdd.green 均非空。
- review 中不存在 resolved 为 false 的 P0、P1、P2 条目。
- loop.max_cycles 取值 1..5 且 loop.cycles_used 不大于 loop.max_cycles。

## 自查命令（提交前在工作区执行）
```bash
python3 .agents/skills/mozi-plan/scripts/delivery_contracts.py build-result .mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-design.md /Users/andy/Workspace/github/andycai/nextasset/.mozi/work/artifacts/nextasset/build-results/nextasset-loading-runtime-build-result.json
```
必须输出 {"ok": true, "issues": []}。
