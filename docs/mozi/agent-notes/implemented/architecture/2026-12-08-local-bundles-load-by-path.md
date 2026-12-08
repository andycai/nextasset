# Agent Note: 本地包体按路径交给引擎，不再整包进托管数组

Status: implemented

## 问题

本地加载把整个包体读进托管字节数组再交给引擎（`FileAccess.ReadAllBytes` → `AssetBundle.LoadFromMemoryAsync`）。一份 14MB 的包体在加载期间要额外占一份托管堆峰值，包越大越明显，而包体本来就已经在磁盘上。

## 决策

供给口仍然只有一个：`IBundlePayloadProvider`。当本地来源能交出物理路径（新增可选能力 `IDirectPathPayloadProvider`，由 `FileAccessPayloadProvider` 实现；`FileAccessBase` 统一实现既有的 `IPhysicalPathProvider`），且没有挂解密器时，`LoadBundleOperation` 直接调用 `IAssetEngine.CreateBundleFromPath`（`AssetBundle.LoadFromFileAsync`），字节一个都不读。挂了解密器、来源交不出路径、或内置目录是 URL 时，走的仍是原来的字节路径——同一个端口的另一种取法，不新增并列端口。

## 曾考虑的替代方案

**再加一个「路径供给」端口**：两个并列接口意味着调用方要在两处分支，且要自己决定优先级，未选择；把路径能力并进同一个供给口，判定只发生在 `LoadBundleOperation` 一处。**每个调用点各自判断能否用路径**：解密器与来源能力的判定会在多处重复，漏一处就是静默加载密文。**始终用 `LoadFromFile`**：会绕过解密器，把密文包直接喂给引擎。

## 后果

`docs/mozi/local/ARCHITECTURE.md` 的契约由「包体字节只有一个供给口」改为「包体供给只有一个口：字节或路径」。挂解密器时路径不可用（密文路径解密不出来），必须走字节。平台桥接来源（不实现 `IPhysicalPathProvider`）与 WebGL/小游戏 URL 来源行为不变。`EditorAssetEngine.CreateBundleFromPath` 立即成功——模拟模式没有真包体可映射，走到那里说明调用方绕过了模拟的跳过读取分支。
