# 3. 踩坑与项目事实

*命令报错、代码缺陷、技术陷阱，以及反复搞错的项目结构事实*

- [2026-10-14｜命令失败] **Unity `-runTests` 与 `-quit` 互斥会静默空跑：** 设计的验证命令写成 `-batchmode -runTests ... -quit`，Unity 2022 + Test Framework 1.1.33 下退出码 0 但一个测试都不执行、也不产出 `-testResults` XML，看起来像通过 -> 命令行跑测试时去掉 `-quit`；并且每次运行后都要解析结果 XML，把 `total/passed` 数量当作证据，匹配 0 个测试一律按失败处理（退出码 0 不能作为测试通过的证据）。
- [2026-10-15｜更优做法] **被设计与既有断言覆盖的"死机制"不是 finding：** 我把 `DownloadTask.TempPath` 与 `CleanupStaleArtifacts` 判为「只删不写、无用文件系统调用」的 P3 死代码，实际它是 download FRD AC-18（残留临时文件不作为续传依据）的实现，且已有 5 条断言（`DownloadTaskTests.AC18_StaleTempFile_IsIgnored` 等）覆盖 —— 按其建议删除会同时破坏设计与测试 -> 审查定级前先在设计/FRD 与既有测试里找反证（grep 该机制名或行为关键词）；「无生产调用者」对面向宿主的框架公开入口本身不构成缺陷证据（本仓 `CancelAll`、`GetPackage` 同类）。
