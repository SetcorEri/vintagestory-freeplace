using Vintagestory.API.Config;

namespace FreePlace
{
    /// <summary>按 <c>freeplace</c> 域查询译文。调用时使用语言文件中的短键名。</summary>
    public static class Loc
    {
        public static string L(string key, params object[] args)
        {
            string full = "freeplace:" + key;
            if (args == null || args.Length == 0) return Lang.GetUnformatted(full);
            return Lang.Get(full, args);
        }
    }
}
