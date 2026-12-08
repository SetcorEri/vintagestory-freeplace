using Vintagestory.API.Config;

namespace FreePlace
{
    /// <summary>
    /// 语言查询入口。语言包在 assets/freeplace/lang/ 下，键不带域前缀，
    /// 加载时会被写成 "freeplace:键"，所以这里统一加前缀。
    /// </summary>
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
