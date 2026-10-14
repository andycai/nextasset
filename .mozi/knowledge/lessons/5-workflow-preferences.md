# 5. 工作流与偏好

*个人研发习惯和工具偏好*

- [2026-10-14｜用户纠正] **宿主适配器按用户意图选择，不按环境变量探测：** 本会话 `HERDR_ENV=1` 且 `herdr` CLI 可用（pane `w1:p1B`，workspace `w1` 标签 `mozi`，`HERDR_STARTUP_CWD` 为 mozi 仓库），我据此把 herdr 当作多计划隔离的 ExecutionAdapter，建了 herdr worktree 与 na-s1 worker -> 环境变量只证明 pane 在 herdr 里，不证明用户要 herdr 驱动任务；用户未明确提及 Herdr 时不用 herdr，隔离改用会话工作区内的 `.worktrees/`，能力不足时按 `blocked` 停止而不是换宿主。
