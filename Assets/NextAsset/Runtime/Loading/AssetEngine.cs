using System;
using NextAsset.Utility;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading
{
    /// <summary>
    /// 引擎异步请求窄抽象：Priority 访问器直接读写本机 UnityEngine.AsyncOperation.priority，
    /// 因此对请求优先级的观测等同于对本机异步对象的观测。
    /// </summary>
    public interface IEngineRequest
    {
        int Priority { get; set; }

        bool IsDone { get; }

        bool IsSucceeded { get; }

        string Error { get; }

        float Progress { get; }

        AssetBundle Bundle { get; }

        UnityEngine.Object Result { get; }

        UnityEngine.Object[] AllResults { get; }

        Scene Scene { get; }

        UnityEngine.AsyncOperation NativeOperation { get; }

        bool AllowSceneActivation { set; }
    }

    /// <summary>
    /// 资源引擎窄抽象：包创建、资源与子资源加载、场景加载与卸载。
    /// 所有加载方法必须把调用方优先级写入本机异步请求。
    /// </summary>
    public interface IAssetEngine
    {
        /// <summary>
        /// 把清单记录的包内加载键解析为引擎侧加载名；返回假时该资源无法加载。
        /// 真机实现直接用包内键（完整资源路径），编辑器实现用工程路径。
        /// </summary>
        bool TryResolveLoadName(string address, string assetPath, out string loadName);

        IEngineRequest CreateBundle(string bundleName, byte[] data, int priority);

        /// <summary>
        /// 按物理路径创建包体：引擎自己把文件映射进来，调用方不必先读出一份托管字节数组。
        /// 只有「包体就在本地且没有解密密」时才可用；其它情况走 <see cref="CreateBundle"/>。
        /// </summary>
        IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority);

        IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);

        IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);

        /// <summary>
        /// 加载包内全部资源（不是某个资源的子资源）。清单里没有独立寻址键的资源只能从这里拿到，
        /// 因此它必须走引擎的整包加载接口，不能用子资源加载冒充。
        /// <paramref name="loadName"/> 只供没有包体概念的编辑器模拟使用，真机实现忽略它。
        /// </summary>
        IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);

        IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority);

        void UnloadScene(Scene scene);

        /// <summary>释放包创建请求产出的本机包体。</summary>
        void UnloadBundle(IEngineRequest bundleRequest);
    }

    internal enum EEngineResultKind
    {
        Bundle = 0,
        Asset = 1,
        SubAssets = 2,
        Scene = 3,
        All = 4,
    }

    /// <summary>
    /// 同步引擎窄抽象：只有支持「立即完成」的引擎才实现它。
    /// 本地来源的异步请求要等引擎线程，同步加载必须走引擎自己的阻塞接口，
    /// 因此把同步能力单独拆成一个可选接口，而不是往 <see cref="IAssetEngine"/> 上堆方法。
    /// </summary>
    public interface ISyncAssetEngine
    {
        IEngineRequest CreateBundleImmediate(string bundleName, byte[] data, int priority);

        IEngineRequest CreateBundleFromPathImmediate(string bundleName, string physicalPath, int priority);

        IEngineRequest LoadAssetImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);

        IEngineRequest LoadSubAssetsImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);

        IEngineRequest LoadAllImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority);
    }

    /// <summary>
    /// 真机引擎实现：包创建请求、资源加载请求与场景加载请求的 priority 一律赋值为调用方传入值。
    /// </summary>
    public class UnityAssetEngine : IAssetEngine, ISyncAssetEngine
    {
        public virtual bool TryResolveLoadName(string address, string assetPath, out string loadName)
        {
            loadName = assetPath;
            return !string.IsNullOrEmpty(assetPath);
        }

        public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
        {
            if (data == null || data.Length == 0)
            {
                return new ImmediateRequest(priority, "包体字节为空: " + bundleName);
            }

            AssetBundleCreateRequest native = AssetBundle.LoadFromMemoryAsync(data);
            if (native == null)
            {
                return new ImmediateRequest(priority, "包创建请求创建失败: " + bundleName);
            }

            EnginePriority.Apply(native, priority); // 优先级透传：本机 AssetBundleCreateRequest.priority
            return new NativeRequest(native, EEngineResultKind.Bundle, priority, null);
        }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            if (string.IsNullOrEmpty(physicalPath))
            {
                return new ImmediateRequest(priority, "包体路径为空: " + bundleName);
            }

            AssetBundleCreateRequest native = AssetBundle.LoadFromFileAsync(physicalPath);
            if (native == null)
            {
                return new ImmediateRequest(priority, "包创建请求创建失败: " + bundleName);
            }

            EnginePriority.Apply(native, priority); // 优先级透传：本机 AssetBundleCreateRequest.priority
            return new NativeRequest(native, EEngineResultKind.Bundle, priority, null);
        }

        public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadFromBundle(bundleRequest, loadName, assetType, priority, EEngineResultKind.Asset,
                "包未就绪: " + loadName, "资源加载请求创建失败: " + loadName);
        }

        public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadFromBundle(bundleRequest, loadName, assetType, priority, EEngineResultKind.SubAssets,
                "包未就绪: " + loadName, "子资源加载请求创建失败: " + loadName);
        }

        public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadFromBundle(bundleRequest, loadName, assetType, priority, EEngineResultKind.All,
                "包未就绪: 全部资源", "全部资源加载请求创建失败");
        }

        /// <summary>
        /// 三种加载共用的骨架：判包就绪、调对应的引擎接口、透传优先级、包装成请求。
        /// 失败文案由调用方给，保持对外错误消息一字不改。
        /// </summary>
        private static IEngineRequest LoadFromBundle(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority,
            EEngineResultKind kind, string bundleMissing, string createFailed)
        {
            // 包就绪判定基于包创建请求本身：请求为空或未产出包体一律判失败，调用方不得绕过。
            AssetBundle bundle = bundleRequest?.Bundle;
            if (bundle == null)
            {
                return new ImmediateRequest(priority, bundleMissing);
            }

            AssetBundleRequest native;
            switch (kind)
            {
                case EEngineResultKind.Asset:
                    native = assetType == null ? bundle.LoadAssetAsync(loadName) : bundle.LoadAssetAsync(loadName, assetType);
                    break;
                case EEngineResultKind.SubAssets:
                    native = assetType == null
                        ? bundle.LoadAssetWithSubAssetsAsync(loadName)
                        : bundle.LoadAssetWithSubAssetsAsync(loadName, assetType);
                    break;
                default:
                    native = assetType == null ? bundle.LoadAllAssetsAsync() : bundle.LoadAllAssetsAsync(assetType);
                    break;
            }

            if (native == null)
            {
                return new ImmediateRequest(priority, createFailed);
            }

            EnginePriority.Apply(native, priority); // 优先级透传：本机 AssetBundleRequest.priority
            return new NativeRequest(native, kind, priority, null);
        }

        public IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority)
        {
            return SceneRequests.Load(scenePath, mode, priority);
        }

        public void UnloadScene(Scene scene)
        {
            SceneRequests.Unload(scene);
        }

        /// <summary>真正释放本机包体：延迟卸载若只清托管标志，本机包与其已加载资源内存不会回收。</summary>
        public void UnloadBundle(IEngineRequest bundleRequest)
        {
            AssetBundle bundle = bundleRequest?.Bundle;
            if (bundle != null)
            {
                bundle.Unload(false);
            }
        }

        /// <summary>同步创建包体：阻塞当前线程直到包体映射完成，只用于本地来源。</summary>
        public IEngineRequest CreateBundleImmediate(string bundleName, byte[] data, int priority)
        {
            if (data == null || data.Length == 0)
            {
                return new ImmediateRequest(priority, "包体字节为空: " + bundleName);
            }

            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            var request = new ImmediateRequest(
                priority, bundle == null ? "包创建失败: " + bundleName : null);
            request.SetBundle(bundle);
            return request;
        }

        public IEngineRequest CreateBundleFromPathImmediate(string bundleName, string physicalPath, int priority)
        {
            if (string.IsNullOrEmpty(physicalPath))
            {
                return new ImmediateRequest(priority, "包体路径为空: " + bundleName);
            }

            AssetBundle bundle = AssetBundle.LoadFromFile(physicalPath);
            var request = new ImmediateRequest(
                priority, bundle == null ? "包创建失败: " + bundleName : null);
            request.SetBundle(bundle);
            return request;
        }

        public IEngineRequest LoadAssetImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            AssetBundle bundle = bundleRequest?.Bundle;
            if (bundle == null)
            {
                return new ImmediateRequest(priority, "包未就绪: " + loadName);
            }

            UnityEngine.Object asset = assetType == null
                ? bundle.LoadAsset(loadName)
                : bundle.LoadAsset(loadName, assetType);
            var request = new ImmediateRequest(
                priority, asset == null ? "包内资源不存在: " + loadName : null);
            request.SetResult(asset);
            return request;
        }

        public IEngineRequest LoadSubAssetsImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            AssetBundle bundle = bundleRequest?.Bundle;
            if (bundle == null)
            {
                return new ImmediateRequest(priority, "包未就绪: " + loadName);
            }

            UnityEngine.Object[] assets = assetType == null
                ? bundle.LoadAssetWithSubAssets(loadName)
                : bundle.LoadAssetWithSubAssets(loadName, assetType);
            var request = new ImmediateRequest(
                priority, assets == null || assets.Length == 0 ? "包内子资源不存在: " + loadName : null);
            request.SetResults(assets);
            return request;
        }

        public IEngineRequest LoadAllImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            AssetBundle bundle = bundleRequest?.Bundle;
            if (bundle == null)
            {
                return new ImmediateRequest(priority, "包未就绪: " + loadName);
            }

            UnityEngine.Object[] assets = assetType == null
                ? bundle.LoadAllAssets()
                : bundle.LoadAllAssets(assetType);
            var request = new ImmediateRequest(
                priority, assets == null || assets.Length == 0 ? "包内没有资源: " + loadName : null);
            request.SetResults(assets);
            return request;
        }
    }


    /// <summary>
    /// 本机异步请求的优先级透传。
    /// 没有图形设备时（批处理 -nographics、无显卡服务器）引擎没有加载线程优先级可言，
    /// 直接写 priority 会触发原生断言「Undefined thread priority」；此时跳过赋值，语义等价。
    /// </summary>
    /// <summary>
    /// 场景加载与卸载：两个引擎实现在这两步上完全一样，放在一处就只可能有一套语义。
    /// </summary>
    internal static class SceneRequests
    {
        public static IEngineRequest Load(string scenePath, LoadSceneMode mode, int priority)
        {
            UnityEngine.AsyncOperation native = SceneManager.LoadSceneAsync(scenePath, mode);
            if (native == null)
            {
                return new ImmediateRequest(priority, "场景加载请求创建失败: " + scenePath);
            }

            EnginePriority.Apply(native, priority); // 优先级透传：本机场景加载 UnityEngine.AsyncOperation.priority
            return new NativeRequest(native, EEngineResultKind.Scene, priority, scenePath);
        }

        public static void Unload(Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                SceneManager.UnloadSceneAsync(scene);
            }
        }
    }

    internal static class EnginePriority
    {
        // 每条请求都查一次 SystemInfo 没有必要：设备类型在进程内不变。
        private static readonly bool s_Prioritizable =
            UnityEngine.SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        public static bool IsPrioritizable => s_Prioritizable;

        /// <summary>
        /// 调度优先级到引擎优先级的映射：底层只认 0(Low)/1(BelowNormal)/2(Normal)/4(High)，
        /// 其他取值会被原生层断言「Undefined thread priority」。调用方的优先级是抽象档位，不能直写。
        /// </summary>
        public static int Map(int priority)
        {
            if (priority <= 0) return 0;
            if (priority == 1) return 1;
            if (priority <= 2) return 2;
            return 4;
        }

        public static void Apply(UnityEngine.AsyncOperation operation, int priority)
        {
            if (operation != null && IsPrioritizable)
            {
                operation.priority = Map(priority);
            }
        }
    }

    /// <summary>本机异步请求包装：Priority 直接读写底层 UnityEngine.AsyncOperation.priority。</summary>
    internal sealed class NativeRequest : IEngineRequest
    {
        private readonly UnityEngine.AsyncOperation m_Native;
        private readonly EEngineResultKind m_Kind;
        private readonly string m_ScenePath;
        private int m_Priority;
        private UnityEngine.Object[] m_AllAssets;

        public NativeRequest(UnityEngine.AsyncOperation native, EEngineResultKind kind, int priority, string scenePath)
        {
            m_Native = native;
            m_Kind = kind;
            m_ScenePath = scenePath ?? string.Empty;
            Priority = priority;
        }

        public int Priority
        {
            get => EnginePriority.IsPrioritizable ? m_Native.priority : m_Priority;
            set
            {
                m_Priority = value;
                EnginePriority.Apply(m_Native, value);
            }
        }

        public bool IsDone => m_Native.isDone;

        public bool IsSucceeded
        {
            get
            {
                if (!m_Native.isDone)
                {
                    return false;
                }

                switch (m_Kind)
                {
                    case EEngineResultKind.Bundle:
                        return Bundle != null;
                    case EEngineResultKind.Asset:
                        return BundleRequest?.asset != null;
                    case EEngineResultKind.SubAssets:
                    case EEngineResultKind.All:
                        return AllAssetsOf(BundleRequest).Length > 0;
                    case EEngineResultKind.Scene:
                        return Scene.IsValid();
                    default:
                        return true;
                }
            }
        }

        public string Error => IsDone && !IsSucceeded ? "本机异步请求未返回结果" : string.Empty;

        public float Progress => m_Native.progress;

        public AssetBundle Bundle => (m_Native as AssetBundleCreateRequest)?.assetBundle;

        public UnityEngine.Object Result => m_Kind == EEngineResultKind.Bundle ? Bundle : (UnityEngine.Object)BundleRequest?.asset;

        public UnityEngine.Object[] AllResults => AllAssetsOf(BundleRequest);

        /// <summary>
        /// 引擎每次读 `allAssets` 都会新分配一个数组，而完成路径会反复问「有没有结果」。
        /// 完成后取一次并缓存；未完成时按原样返回，不把半成品缓存下来。
        /// </summary>
        private UnityEngine.Object[] AllAssetsOf(UnityEngine.AssetBundleRequest request)
        {
            if (request == null)
            {
                return Array.Empty<UnityEngine.Object>();
            }

            if (!m_Native.isDone)
            {
                return request.allAssets ?? Array.Empty<UnityEngine.Object>();
            }

            return m_AllAssets ?? (m_AllAssets = request.allAssets ?? Array.Empty<UnityEngine.Object>());
        }

        public Scene Scene => string.IsNullOrEmpty(m_ScenePath) ? default : SceneManager.GetSceneByPath(m_ScenePath);

        public UnityEngine.AsyncOperation NativeOperation => m_Native;

        public bool AllowSceneActivation
        {
            set => m_Native.allowSceneActivation = value;
        }

        private AssetBundleRequest BundleRequest => m_Native as AssetBundleRequest;
    }

    /// <summary>立即完成的请求：用于编辑器模拟与失败结论；Priority 为记录值。</summary>
    internal sealed class ImmediateRequest : IEngineRequest
    {
        private readonly string m_Error;
        private int m_Priority;
        private AssetBundle m_Bundle;
        private UnityEngine.Object m_Result;
        private UnityEngine.Object[] m_AllResults = Array.Empty<UnityEngine.Object>();

        public ImmediateRequest(int priority, string error)
        {
            m_Priority = priority;
            m_Error = error ?? string.Empty;
        }

        public int Priority
        {
            get => m_Priority;
            set => m_Priority = value;
        }

        public bool IsDone => true;

        public bool IsSucceeded => m_Error.Length == 0;

        public string Error => m_Error;

        public float Progress => IsSucceeded ? 1f : 0f;

        public AssetBundle Bundle => m_Bundle;

        public UnityEngine.Object Result => m_Result;

        public UnityEngine.Object[] AllResults => m_AllResults;

        public Scene Scene => default;

        public UnityEngine.AsyncOperation NativeOperation => null;

        public bool AllowSceneActivation
        {
            set { }
        }

        public void SetResult(UnityEngine.Object result)
        {
            m_Result = result;
        }

        public void SetBundle(AssetBundle bundle)
        {
            m_Bundle = bundle;
        }

        public void SetResults(UnityEngine.Object[] results)
        {
            m_AllResults = results ?? Array.Empty<UnityEngine.Object>();
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// 编辑器模拟引擎：按工程资源直读，不读取也不产生任何包体文件。
    /// 寻址键按默认寻址规则（去扩展名小写相对路径）解析为工程路径；场景仍走本机场景加载。
    /// </summary>
    public sealed class EditorAssetEngine : IAssetEngine, ISyncAssetEngine
    {
        private static System.Collections.Generic.Dictionary<string, string> s_PathByKey;
        private System.Collections.Generic.IReadOnlyDictionary<string, string> m_AddressPathMap;

        /// <summary>清空路径缓存；资源新增或改名后由调用方调用。</summary>
        public static void ResetPathCache()
        {
            s_PathByKey = null;
        }

        /// <summary>注入寻址键到工程路径的映射；注入后优先于把寻址键本身当工程路径查找，供编辑器模拟使用自定义寻址键。</summary>
        public void SetAddressPathMap(System.Collections.Generic.IReadOnlyDictionary<string, string> addressPathMap)
        {
            m_AddressPathMap = addressPathMap;
        }

        /// <summary>
        /// 编辑器模拟按工程路径加载：清单里的包内加载键就是工程路径，直接用它。
        /// 键缺失或大小写不符时退回寻址键映射，兼容手写清单与旧样例。
        /// </summary>
        public bool TryResolveLoadName(string address, string assetPath, out string loadName)
        {
            // 只判「这个工程路径是不是一个资源」，不真的把资源加载出来：
            // 每个加载入口都会走这里，LoadAssetAtPath 会为了判空而实例化整个资源。
            // 目录在 AssetPathToGUID 里也有 GUID，但清单里的加载键只会是资源路径（构建期收集的资产），不是目录。
            if (!string.IsNullOrEmpty(assetPath)
                && !string.IsNullOrEmpty(UnityEditor.AssetDatabase.AssetPathToGUID(assetPath)))
            {
                loadName = assetPath;
                return true;
            }

            if (m_AddressPathMap != null)
            {
                string lookup = address ?? string.Empty;
                if (m_AddressPathMap.TryGetValue(lookup, out loadName)
                    || m_AddressPathMap.TryGetValue(lookup.ToLowerInvariant(), out loadName))
                {
                    return true;
                }
            }

            EnsurePathMap();
            string key = address ?? string.Empty;
            if (s_PathByKey.TryGetValue(key, out loadName))
            {
                return true;
            }

            if (s_PathByKey.TryGetValue(key.ToLowerInvariant(), out loadName))
            {
                return true;
            }

            loadName = null;
            return false;
        }

        public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
        {
            // 编辑器模拟不产生包体：包创建请求立即成功，既不读磁盘也不写文件。
            return new ImmediateRequest(priority, null);
        }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            // 模拟模式下没有真包体可映射；走到这里说明调用方绕过了 SkipPayloadRead，按同一语义立即成功。
            return new ImmediateRequest(priority, null);
        }

        public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            UnityEngine.Object asset = assetType == null
                ? UnityEditor.AssetDatabase.LoadMainAssetAtPath(loadName)
                : UnityEditor.AssetDatabase.LoadAssetAtPath(loadName, assetType);
            var request = new ImmediateRequest(priority, asset == null ? "工程资源不存在: " + loadName : null);
            request.SetResult(asset);
            return request;
        }

        public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            UnityEngine.Object[] assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(loadName);
            if (assetType != null && assets != null)
            {
                var filtered = new System.Collections.Generic.List<UnityEngine.Object>();
                for (int i = 0; i < assets.Length; i++)
                {
                    if (assets[i] != null && assetType.IsInstanceOfType(assets[i]))
                    {
                        filtered.Add(assets[i]);
                    }
                }

                assets = filtered.ToArray();
            }

            var request = new ImmediateRequest(
                priority,
                assets == null || assets.Length == 0 ? "工程资源不存在: " + loadName : null);
            request.SetResults(assets);
            if (assets != null && assets.Length > 0)
            {
                request.SetResult(assets[0]);
            }

            return request;
        }

        /// <summary>
        /// 编辑器模拟没有包体，无法按包取全部资源：退化为「该工程路径下的全部资源」。
        /// 真机语义由 <see cref="UnityAssetEngine.LoadAll"/> 提供，二者在「包里没有独立寻址键的资源」
        /// 这一种情况下结果不同，模拟模式不能用来验收整包加载。
        /// </summary>
        public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadSubAssets(bundleRequest, loadName, assetType, priority);
        }

        public IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority)
        {
            return SceneRequests.Load(scenePath, mode, priority);
        }

        public void UnloadScene(Scene scene)
        {
            SceneRequests.Unload(scene);
        }

        /// <summary>编辑器模拟不产生包体，故无可释放的本机包。</summary>
        public void UnloadBundle(IEngineRequest bundleRequest)
        {
        }

        public IEngineRequest CreateBundleImmediate(string bundleName, byte[] data, int priority)
        {
            return new ImmediateRequest(priority, null);
        }

        public IEngineRequest CreateBundleFromPathImmediate(string bundleName, string physicalPath, int priority)
        {
            return new ImmediateRequest(priority, null);
        }

        public IEngineRequest LoadAssetImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadAsset(bundleRequest, loadName, assetType, priority);
        }

        public IEngineRequest LoadSubAssetsImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadSubAssets(bundleRequest, loadName, assetType, priority);
        }

        public IEngineRequest LoadAllImmediate(
            IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            return LoadAll(bundleRequest, loadName, assetType, priority);
        }

        private static void EnsurePathMap()
        {
            if (s_PathByKey != null)
            {
                return;
            }

            var map = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
            string[] guids = UnityEditor.AssetDatabase.FindAssets(string.Empty, new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path) || UnityEditor.AssetDatabase.IsValidFolder(path))
                {
                    continue;
                }

                string normalized = PathUtility.Normalize(path);
                map[normalized] = normalized;
                string lower = normalized.ToLowerInvariant();
                map[lower] = normalized;
                int dot = lower.LastIndexOf('.');
                int slash = lower.LastIndexOf('/');
                if (dot > slash)
                {
                    map[lower.Substring(0, dot)] = normalized;
                }
            }

            s_PathByKey = map;
        }
    }
#endif
}
