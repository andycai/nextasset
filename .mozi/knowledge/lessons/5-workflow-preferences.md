# 5. 工作流与偏好

*个人研发习惯和工具偏好*

- [2026-10-14｜用户纠正] **宿主适配器按用户意图选择，不按环境变量探测：** 本会话 `HERDR_ENV=1` 且 `herdr` CLI 可用（pane `w1:p1B`，workspace `w1` 标签 `mozi`，`HERDR_STARTUP_CWD` 为 mozi 仓库），我据此把 herdr 当作多计划隔离的 ExecutionAdapter，建了 herdr worktree 与 na-s1 worker -> 环境变量只证明 pane 在 herdr 里，不证明用户要 herdr 驱动任务；用户未明确提及 Herdr 时不用 herdr，隔离改用会话工作区内的 `.worktrees/`，能力不足时按 `blocked` 停止而不是换宿主。
- [2026-10-14｜更优做法] **大切片委派：规格落盘 + 短提示词，不让 worker 自己读规划文档：** 让子代理「读设计/计划/FRD/任务包再实施」时，同一 loading-runtime 切片连续三次耗尽上下文或长时间零产出 —— 规划文档合计近 500 行且要求反复回查，读取本身就吃掉大半窗口 -> 把确切的公开 API、验收条件、执行步骤与 BuildResult 格式写成工作区内一份 `S5-SPEC.md`，提示词只保留「读这份规格 + 只读它列出的代码 + 不要读规划文档」，worker 的窗口几乎全部留给实现。
