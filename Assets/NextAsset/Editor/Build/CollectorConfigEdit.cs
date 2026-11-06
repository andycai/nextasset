using NextAsset.Editor.Collector;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 收集配置的结构性编辑：统一在这里做 <see cref="Undo.RecordObject"/>，窗口只调用这里。
    /// <para>
    /// 窗口里直接改配置时 Ctrl+Z 是无效的：误删一个收集组、改错包名都只能手工重填。
    /// 把「记录撤销 → 变更 → 标脏」收到一处，既是唯一入口，也能被断言钉住；
    /// 散落在每个按钮回调里就只能靠手点验收。
    /// </para>
    /// <para>
    /// 失败的操作不写撤销步：越界与「删到空」先按配置自身的条件挡一次，
    /// 否则每次误点都会留下一个什么都不做、却要按一次 Ctrl+Z 才能跳过的撤销步。
    /// </para>
    /// </summary>
    public static class CollectorConfigEdit
    {
        private const string UndoLabel = "NextAsset 收集配置: ";

        /// <summary>新增收集包；重名或空名返回 null（不记录撤销）。</summary>
        public static CollectorPackage AddPackage(CollectorConfig config, string packageName)
        {
            if (config == null || string.IsNullOrEmpty(packageName))
            {
                return null;
            }

            if (config.FindPackage(packageName) != null)
            {
                return null;
            }

            Undo.RecordObject(config, UndoLabel + "添加收集包");
            CollectorPackage created = config.AddPackage(packageName);
            MarkDirty(config, created != null);
            return created;
        }

        /// <summary>删除指定下标的收集包；越界或删到空返回假（不记录撤销）。</summary>
        public static bool RemovePackageAt(CollectorConfig config, int index)
        {
            if (config == null || index < 0 || index >= config.Packages.Count || config.Packages.Count <= 1)
            {
                return false;
            }

            Undo.RecordObject(config, UndoLabel + "删除收集包");
            bool removed = config.RemovePackageAt(index);
            MarkDirty(config, removed);
            return removed;
        }

        /// <summary>调整收集包顺序；任一越界或同位置返回假（不记录撤销）。</summary>
        public static bool MovePackage(CollectorConfig config, int from, int to)
        {
            if (config == null
                || from < 0 || from >= config.Packages.Count
                || to < 0 || to >= config.Packages.Count
                || from == to)
            {
                return false;
            }

            Undo.RecordObject(config, UndoLabel + "调整收集包顺序");
            bool moved = config.MovePackage(from, to);
            MarkDirty(config, moved);
            return moved;
        }

        /// <summary>往指定收集包追加一个组。</summary>
        public static CollectGroup AddGroup(CollectorConfig config, CollectorPackage package, string name)
        {
            if (config == null || package == null)
            {
                return null;
            }

            Undo.RecordObject(config, UndoLabel + "添加收集组");
            CollectGroup created = config.AddGroup(package, name);
            MarkDirty(config, created != null);
            return created;
        }

        /// <summary>删除指定收集包里指定下标的组；越界返回假（不记录撤销）。</summary>
        public static bool RemoveGroupAt(CollectorConfig config, CollectorPackage package, int index)
        {
            if (config == null || package == null || index < 0 || index >= package.Groups.Count)
            {
                return false;
            }

            Undo.RecordObject(config, UndoLabel + "删除收集组");
            bool removed = config.RemoveGroupAt(package, index);
            MarkDirty(config, removed);
            return removed;
        }

        /// <summary>调整收集组顺序；任一越界或同位置返回假（不记录撤销）。</summary>
        public static bool MoveGroup(CollectorConfig config, CollectorPackage package, int from, int to)
        {
            if (config == null || package == null
                || from < 0 || from >= package.Groups.Count
                || to < 0 || to >= package.Groups.Count
                || from == to)
            {
                return false;
            }

            Undo.RecordObject(config, UndoLabel + "调整收集组顺序");
            bool moved = config.MoveGroup(package, from, to);
            MarkDirty(config, moved);
            return moved;
        }

        /// <summary>
        /// 为「窗口里直接改字段」记录一次撤销。调用方在 BeginChangeCheck/EndChangeCheck 之间
        /// 改完字段后调用：只在确有改动时记录，避免每帧刷新都塞一个撤销步。
        /// </summary>
        public static void RecordFieldEdit(CollectorConfig config, string what)
        {
            if (config == null)
            {
                return;
            }

            Undo.RecordObject(config, UndoLabel + (what ?? "修改字段"));
            EditorUtility.SetDirty(config);
        }

        private static void MarkDirty(CollectorConfig config, bool changed)
        {
            if (changed)
            {
                EditorUtility.SetDirty(config);
            }
        }
    }
}
