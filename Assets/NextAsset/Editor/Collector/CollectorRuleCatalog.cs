using System;
using System.Collections.Generic;
using System.Reflection;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 打包规则扩展点：把一组资源划分成包。
    /// 内建的三种策略（<see cref="EBundlePackStrategy"/>）仍然走原路径；
    /// 项目需要自己的分包逻辑时实现本接口，收集组里填规则名即可，不必改框架代码。
    /// 返回的包名必须满足 <see cref="CollectorRule.IsValidBundleName"/>。
    /// </summary>
    public interface IBundlePackRule
    {
        /// <summary>规则名：收集组里填的就是它，必须唯一且稳定（会写进资产）。</summary>
        string Name { get; }

        /// <summary>按规则分包；assetPaths 已排序去重，tags 是组标签。</summary>
        List<CollectedBundle> Pack(
            CollectGroup group,
            string collectRoot,
            IReadOnlyList<string> assetPaths,
            string[] tags);
    }

    /// <summary>
    /// 寻址规则扩展点：给出一个资源的对外寻址键（小写化由调用方统一处理）。
    /// 内建的四种规则（<see cref="EAddressRule"/>）仍走原路径；本接口只补充项目自定义规则。
    /// 失败时返回 null 并置 error，收集会以 InvalidGroup 短路。
    /// </summary>
    public interface IAddressRuleProvider
    {
        /// <summary>规则名：收集组里填的就是它，必须唯一且稳定（会写进资产）。</summary>
        string Name { get; }

        /// <summary>计算寻址键；返回 null 表示失败，原因写进 error。</summary>
        string GetAddress(CollectGroup group, string assetPath, CollectorContext context, out string error);
    }

    /// <summary>
    /// 组启用规则扩展点：收集组内填规则名后，是否参与本次收集由规则决定。
    /// 内建的 <see cref="CollectGroup.Enabled"/> 仍然是总开关；空名走旧路径。
    /// </summary>
    public interface IGroupActiveRule
    {
        /// <summary>规则名：收集组里填的就是它，必须唯一且稳定（会写进资产）。</summary>
        string Name { get; }

        /// <summary>规则可用时是否启用该组；无法判断时返回 false 并在收集结果里体现为空组。</summary>
        bool IsActive(CollectGroup group, CollectorContext context);
    }

    /// <summary>
    /// 资源过滤规则扩展点：在忽略模式之后逐个决定资源是否进入收集。
    /// 典型用法是按类型过滤（只收 Scene / Prefab / Texture）；空名不启用。
    /// </summary>
    public interface IAssetFilterRule
    {
        /// <summary>规则名：收集组里填的就是它，必须唯一且稳定（会写进资产）。</summary>
        string Name { get; }

        /// <summary>返回 true 表示保留该资源。</summary>
        bool Keep(CollectGroup group, string assetPath, CollectorContext context);
    }

    /// <summary>
    /// 规则目录：按名解析自定义规则，并列出可选项供窗口下拉。
    /// 只发现显式实现上述接口、有公共无参构造的类型；发现失败不抛异常——
    /// 一个坏程序集不能把整个收集器拖垮。
    /// </summary>
    public static class CollectorRuleCatalog
    {
        private static Dictionary<string, Type> s_PackRules;
        private static Dictionary<string, Type> s_AddressRules;
        private static Dictionary<string, Type> s_ActiveRules;
        private static Dictionary<string, Type> s_FilterRules;

        /// <summary>可用的自定义打包规则名（不含内建枚举项）。</summary>
        public static IReadOnlyList<string> PackRuleNames => Names(ref s_PackRules, typeof(IBundlePackRule));

        /// <summary>可用的自定义寻址规则名（不含内建枚举项）。</summary>
        public static IReadOnlyList<string> AddressRuleNames => Names(ref s_AddressRules, typeof(IAddressRuleProvider));

        /// <summary>可用的组启用规则名。</summary>
        public static IReadOnlyList<string> ActiveRuleNames => Names(ref s_ActiveRules, typeof(IGroupActiveRule));

        /// <summary>可用的资源过滤规则名。</summary>
        public static IReadOnlyList<string> AssetFilterRuleNames => Names(ref s_FilterRules, typeof(IAssetFilterRule));

        /// <summary>按名取打包规则；空名或未知名返回 null（调用方回落到内建枚举）。</summary>
        public static IBundlePackRule CreatePackRule(string name)
        {
            return Create<IBundlePackRule>(name, ref s_PackRules);
        }

        /// <summary>按名取寻址规则；空名或未知名返回 null（调用方回落到内建枚举）。</summary>
        public static IAddressRuleProvider CreateAddressRule(string name)
        {
            return Create<IAddressRuleProvider>(name, ref s_AddressRules);
        }

        /// <summary>按名取组启用规则；空名或未知名返回 null（调用方回落到 Enabled）。</summary>
        public static IGroupActiveRule CreateActiveRule(string name)
        {
            return Create<IGroupActiveRule>(name, ref s_ActiveRules);
        }

        /// <summary>按名取资源过滤规则；空名或未知名返回 null（调用方不启用过滤）。</summary>
        public static IAssetFilterRule CreateAssetFilterRule(string name)
        {
            return Create<IAssetFilterRule>(name, ref s_FilterRules);
        }

        /// <summary>丢弃已发现结果，下次调用重新扫描；新增程序集后由窗口或测试调用。</summary>
        public static void Reset()
        {
            s_PackRules = null;
            s_AddressRules = null;
            s_ActiveRules = null;
            s_FilterRules = null;
        }

        private static T Create<T>(string name, ref Dictionary<string, Type> cache)
            where T : class
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            Dictionary<string, Type> rules = cache ?? (cache = Discover(typeof(T)));
            if (!rules.TryGetValue(name, out Type type))
            {
                return null;
            }

            try
            {
                return Activator.CreateInstance(type) as T;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static IReadOnlyList<string> Names(ref Dictionary<string, Type> cache, Type contract)
        {
            Dictionary<string, Type> rules = cache ?? (cache = Discover(contract));
            var names = new List<string>(rules.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static Dictionary<string, Type> Discover(Type contract)
        {
            var result = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException exception)
                {
                    types = exception.Types;
                }
                catch (Exception)
                {
                    continue;
                }

                if (types == null)
                {
                    continue;
                }

                for (int i = 0; i < types.Length; i++)
                {
                    Type type = types[i];
                    if (type == null || type.IsAbstract || type.IsInterface || !contract.IsAssignableFrom(type))
                    {
                        continue;
                    }

                    if (type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        continue;
                    }

                    string name = RuleNameOf(type);
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    // 同名规则取先发现的：结果稳定，且不让后加载的程序集悄悄顶掉已有规则。
                    if (!result.ContainsKey(name))
                    {
                        result[name] = type;
                    }
                }
            }

            return result;
        }

        private static string RuleNameOf(Type type)
        {
            try
            {
                object instance = Activator.CreateInstance(type);
                PropertyInfo property = type.GetProperty(nameof(IBundlePackRule.Name));
                return property != null ? property.GetValue(instance) as string : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
