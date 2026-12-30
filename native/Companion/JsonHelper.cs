// JSON 辞書アクセス用ヘルパー
using System;
using System.Collections.Generic;
using System.Globalization;

namespace AC8WsoCompanion
{
    internal static class JsonHelper
    {
        public static IDictionary<string, object> AsDict(object obj)
        {
            return obj as IDictionary<string, object>;
        }

        public static string GetString(IDictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool GetBool(IDictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool parsed;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed)) return parsed;
            return fallback;
        }

        public static bool TryGetBool(IDictionary<string, object> d, string key, out bool value)
        {
            value = false;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            if (v is bool)
            {
                value = (bool)v;
                return true;
            }
            return false;
        }

        public static bool TryGetString(IDictionary<string, object> d, string key, out string value)
        {
            value = null;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            string s = v as string;
            if (s != null)
            {
                value = s;
                return true;
            }
            return false;
        }

        public static bool TryGetDouble(IDictionary<string, object> d, string key, out double value)
        {
            value = 0;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            if (v is bool) return false;
            try
            {
                value = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(value) || double.IsInfinity(value)) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static double GetDouble(IDictionary<string, object> d, string key, double fallback)
        {
            double v;
            return TryGetDouble(d, key, out v) ? v : fallback;
        }

        public static int GetInt(IDictionary<string, object> d, string key, int fallback)
        {
            double v;
            return TryGetDouble(d, key, out v) ? (int)Math.Round(v) : fallback;
        }
    }
}
