using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ItemTuner
{
    internal struct TextEdit
    {
        public int Start;
        public int Length;
        public string Replacement;
    }

    /// <summary>
    /// 对 items.json 做「外科手术式」修改：只替换指定物品 _props 里某个数值字段的字面量，
    /// 其余字节保持原样，避免整库重排带来的精度/结构风险。
    /// </summary>
    internal static class JsonPatcher
    {
        // ---------- 基础：定位对象 / 括号匹配 ----------

        public static bool TryFindTopLevelObject(string text, string id, out int objStart, out int objEnd)
        {
            objStart = -1; objEnd = -1;
            string needle = "\"" + id + "\"";
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                int p = idx + needle.Length;
                while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                if (p < text.Length && text[p] == ':')
                {
                    p++;
                    while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                    if (p < text.Length && text[p] == '{')
                    {
                        int end = MatchBrace(text, p);
                        if (end > p) { objStart = p; objEnd = end; return true; }
                    }
                }
                idx = p;
            }
            return false;
        }

        private static int MatchBrace(string text, int openIndex)
        {
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = openIndex; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (c == '\\') { escaped = true; continue; }
                    if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        // 在 [start,end] 范围内找 key 对应的对象（depth 限定为该层的键）
        private static bool TryFindChildObject(string text, int parentStart, int parentEnd, string key, out int childStart, out int childEnd)
        {
            childStart = -1; childEnd = -1;
            int keyPos;
            if (!TryFindTopLevelKey(text, parentStart, parentEnd, key, out keyPos)) return false;
            int p = keyPos + key.Length + 2;          // 跳过 "key" 本身
            while (p < parentEnd && char.IsWhiteSpace(text[p])) p++;
            if (p >= parentEnd || text[p] != ':') return false;
            p++;
            while (p < parentEnd && char.IsWhiteSpace(text[p])) p++;
            if (p >= parentEnd || text[p] != '{') return false;
            int end = MatchBrace(text, p);
            if (end < 0) return false;
            childStart = p; childEnd = end;
            return true;
        }

        /// <summary>找 parent 对象“直接子级”的 key，返回 key 引号起始位置。</summary>
        private static bool TryFindTopLevelKey(string text, int parentStart, int parentEnd, string key, out int keyStart)
        {
            keyStart = -1;
            string quoted = "\"" + key + "\"";
            int depth = 0;
            bool inString = false, escaped = false;
            for (int i = parentStart; i <= parentEnd && i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (c == '\\') { escaped = true; continue; }
                    if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"')
                {
                    if (depth == 1 && string.CompareOrdinal(text, i, quoted, 0, quoted.Length) == 0)
                    {
                        keyStart = i;
                        return true;
                    }
                    inString = true;
                    continue;
                }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            return false;
        }

        public static bool TryFindPropsPropertyRange(string text, string itemId, string propKey, out int valStart, out int valEnd)
        {
            valStart = -1; valEnd = -1;
            if (!TryFindTopLevelObject(text, itemId, out int objStart, out int objEnd)) return false;
            if (!TryFindChildObject(text, objStart, objEnd, "_props", out int propsStart, out int propsEnd)) return false;
            return TryFindKeyValue(text, propsStart, propsEnd, propKey, out valStart, out valEnd);
        }

        // ---------- 嵌套路径（如 Cartridges[0]._max_count） ----------

        private static bool TryFindKeyValue(string text, int objStart, int objEnd, string key, out int valStart, out int valEnd)
        {
            valStart = -1; valEnd = -1;
            int keyPos;
            if (!TryFindTopLevelKey(text, objStart, objEnd, key, out keyPos)) return false;

            int p = keyPos + key.Length + 2;
            while (p < objEnd && char.IsWhiteSpace(text[p])) p++;
            if (p >= objEnd || text[p] != ':') return false;
            p++;
            while (p < objEnd && char.IsWhiteSpace(text[p])) p++;
            if (p >= objEnd) return false;

            valStart = p;
            char c = text[p];
            if (c == '{' || c == '[')
            {
                int e = MatchBrace(text, p);
                if (e < 0) return false;
                valEnd = e;
                return true;
            }
            if (c == '"')
            {
                int e = text.IndexOf('"', p + 1);
                if (e < 0) return false;
                valEnd = e;
                return true;
            }
            int q = p;
            while (q <= objEnd && text[q] != ',' && text[q] != '}' && text[q] != ']') q++;
            valEnd = q - 1;
            return valEnd >= valStart;
        }

        private static bool TryGetArrayElement(string text, int arrStart, int arrEnd, int index, out int elemStart, out int elemEnd)
        {
            elemStart = -1; elemEnd = -1;
            if (arrStart < 0 || arrStart >= text.Length || text[arrStart] != '[') return false;

            int depth = 0, count = 0, cur = -1;
            bool inStr = false, esc = false;

            for (int i = arrStart; i <= arrEnd && i < text.Length; i++)
            {
                char c = text[i];
                if (inStr)
                {
                    if (esc) { esc = false; continue; }
                    if (c == '\\') { esc = true; continue; }
                    if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { if (cur < 0) cur = i; inStr = true; continue; }
                if (c == '{' || c == '[')
                {
                    depth++;
                    if (depth == 2 && cur < 0) cur = i;
                    continue;
                }
                if (c == '}' || c == ']')
                {
                    if (depth == 2)
                    {
                        if (count == index) { elemStart = cur; elemEnd = i; return true; }
                        count++;
                        cur = -1;
                    }
                    depth--;
                    continue;
                }
                if (depth == 1)
                {
                    if (c == ',')
                    {
                        if (cur >= 0)
                        {
                            if (count == index) { elemStart = cur; elemEnd = i - 1; return true; }
                            count++;
                            cur = -1;
                        }
                    }
                    else if (!char.IsWhiteSpace(c) && cur < 0) cur = i;
                }
            }
            return false;
        }

        public static bool TryGetFieldRangeByPath(string text, string itemId, string path,
            out int valueStart, out int valueLength, out bool isString)
        {
            valueStart = -1; valueLength = 0; isString = false;

            int objStart, objEnd;
            if (!TryFindTopLevelObject(text, itemId, out objStart, out objEnd)) return false;

            int curStart, curEnd;
            if (!TryFindChildObject(text, objStart, objEnd, "_props", out curStart, out curEnd)) return false;

            var segs = path.Split('.');
            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                int index = -1;

                int lb = seg.IndexOf('[');
                if (lb >= 0)
                {
                    int rb = seg.IndexOf(']', lb);
                    if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                    seg = seg.Substring(0, lb);
                }

                int vs, ve;
                if (!TryFindKeyValue(text, curStart, curEnd, seg, out vs, out ve)) return false;

                if (index >= 0)
                {
                    int es, ee;
                    if (!TryGetArrayElement(text, vs, ve, index, out es, out ee)) return false;
                    if (i == segs.Length - 1) return false;
                    curStart = es;
                    curEnd = ee;
                    continue;
                }

                if (i == segs.Length - 1)
                {
                    if (text[vs] == '"')
                    {
                        int close = text.IndexOf('"', vs + 1);
                        if (close < 0) return false;
                        valueStart = vs + 1;
                        valueLength = close - vs - 1;
                        isString = true;
                        return valueLength > 0;
                    }
                    int p = vs;
                    while (p <= ve && IsNumberChar(text[p])) p++;
                    if (p == vs) return false;
                    valueStart = vs;
                    valueLength = p - vs;
                    isString = false;
                    return true;
                }

                if (text[vs] != '{') return false;
                int e2 = MatchBrace(text, vs);
                if (e2 < 0) return false;
                curStart = vs;
                curEnd = e2;
            }
            return false;
        }

        // ---------- 数值字段读写 ----------

        public static bool TryGetFieldRange(string text, string itemId, string field, out int valueStart, out int valueLength, out bool isString)
        {
            valueStart = -1; valueLength = 0; isString = false;
            int objStart, objEnd;
            if (!TryFindTopLevelObject(text, itemId, out objStart, out objEnd)) return false;

            int propsStart, propsEnd;
            if (!TryFindChildObject(text, objStart, objEnd, "_props", out propsStart, out propsEnd)) return false;

            int keyPos;
            if (!TryFindTopLevelKey(text, propsStart, propsEnd, field, out keyPos)) return false;

            int p = keyPos + field.Length + 2;
            while (p < propsEnd && char.IsWhiteSpace(text[p])) p++;
            if (p >= propsEnd || text[p] != ':') return false;
            p++;
            while (p < propsEnd && char.IsWhiteSpace(text[p])) p++;

            // 字符串形式（EFT 的 armorClass 等就是 "3" 这种写法）
            if (p < propsEnd && text[p] == '"')
            {
                int close = text.IndexOf('"', p + 1);
                if (close < 0 || close > propsEnd) return false;
                valueStart = p + 1;
                valueLength = close - p - 1;
                isString = true;
                return valueLength > 0;
            }

            int start = p;
            while (p < propsEnd && IsNumberChar(text[p])) p++;
            if (p == start) return false;

            valueStart = start;
            valueLength = p - start;
            isString = false;
            return true;
        }

        public static bool TryGetFieldRange(string text, string itemId, string field, out int valueStart, out int valueLength)
        {
            bool dummy;
            return TryGetFieldRange(text, itemId, field, out valueStart, out valueLength, out dummy);
        }

        // 诊断用：分步返回结果
        public static string Diagnose(string text, string itemId, string field)
        {
            int objStart, objEnd;
            bool okObj = TryFindTopLevelObject(text, itemId, out objStart, out objEnd);
            var sb = new StringBuilder();
            sb.Append("obj=" + okObj);
            if (okObj)
            {
                sb.Append("(" + objStart + ".." + objEnd + ", len=" + (objEnd - objStart) + ")");
                int ps, pe;
                bool okProps = TryFindChildObject(text, objStart, objEnd, "_props", out ps, out pe);
                sb.Append("; props=" + okProps);
                if (okProps)
                {
                    sb.Append("(" + ps + ".." + pe + ")");
                    int kp;
                    bool okKey = TryFindTopLevelKey(text, ps, pe, field, out kp);
                    sb.Append("; key=" + okKey);
                    if (okKey)
                    {
                        sb.Append("(at " + kp + ")");
                        int vs, vl;
                        sb.Append("; range=" + TryGetFieldRange(text, itemId, field, out vs, out vl));
                    }
                }
                else
                {
                    int head = Math.Min(240, objEnd - objStart);
                    sb.Append(" head=" + text.Substring(objStart, head).Replace("\n", " ").Replace("\r", ""));
                }
            }
            else
            {
                int at = text.IndexOf("\"" + itemId + "\"", StringComparison.Ordinal);
                sb.Append(" firstAt=" + at);
                if (at >= 0) sb.Append(" ctx=" + text.Substring(at, Math.Min(120, text.Length - at)).Replace("\n", " ").Replace("\r", ""));
            }
            return sb.ToString();
        }

        private static bool IsNumberChar(char c)
        {
            return (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E';
        }

        private static bool IsNestedPath(string path) => path.IndexOf('[') >= 0 || path.IndexOf('.') >= 0;

        public static bool TryReadField(string text, string itemId, string field, out double value)
        {
            value = 0;
            int s, len;
            bool isString;
            bool ok = IsNestedPath(field)
                ? TryGetFieldRangeByPath(text, itemId, field, out s, out len, out isString)
                : TryGetFieldRange(text, itemId, field, out s, out len, out isString);
            if (!ok) return false;
            return double.TryParse(text.Substring(s, len), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static string Format(double v)
        {
            // 避免科学计数法；最多 10 位小数
            string s = v.ToString("0.##########", CultureInfo.InvariantCulture);
            if (s == "-0") s = "0";
            return s;
        }

        /// <summary>把若干字段改成新值，返回新文本（不落盘）。字符串字段保持字符串写法。</summary>
        public static string ApplyFields(string text, string itemId, IDictionary<string, double> edits)
        {
            var list = new List<TextEdit>();
            foreach (var kv in edits)
            {
                int s, len;
                bool isString;
                bool found = IsNestedPath(kv.Key)
                    ? TryGetFieldRangeByPath(text, itemId, kv.Key, out s, out len, out isString)
                    : TryGetFieldRange(text, itemId, kv.Key, out s, out len, out isString);

                if (!found)
                    throw new InvalidOperationException("物品 " + itemId + " 缺少字段 " + kv.Key);

                string rep = Format(kv.Value);
                // 字符串字段只替换引号内部的内容，引号本身保持不动（避免出现 ""3""）

                list.Add(new TextEdit { Start = s, Length = len, Replacement = rep });
            }
            list.Sort((a, b) => b.Start.CompareTo(a.Start));
            var sb = new StringBuilder(text);
            foreach (var e in list)
            {
                sb.Remove(e.Start, e.Length);
                sb.Insert(e.Start, e.Replacement);
            }
            return sb.ToString();
        }

        // Read the root once. Each patch is bounded by one root property, preserving other bytes.
        public static string ApplyBatch(string text, IReadOnlyDictionary<string, Dictionary<string, double>> batch)
        {
            if (batch.Count == 0) return text;
            byte[] input = Encoding.UTF8.GetBytes(text);
            var reader = new Utf8JsonReader(input, new JsonReaderOptions
            {
                AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("物品库的根节点格式错误。");
            var found = new HashSet<string>(StringComparer.Ordinal);
            var output = new StringBuilder(text.Length);
            int copied = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new JsonException("物品库中存在无效的模板标识。");
                int start = checked((int)reader.TokenStartIndex);
                var id = reader.GetString();
                if (!reader.Read()) throw new JsonException("模板数据不完整。");
                reader.Skip();
                if (!batch.TryGetValue(id, out var edits)) continue;
                if (!found.Add(id)) throw new JsonException("模板 ID 重复：" + id);
                int end = checked((int)reader.BytesConsumed);
                var fragment = "{" + Encoding.UTF8.GetString(input, start, end - start) + "}";
                var updated = ApplyFields(fragment, id, edits);
                Validate(updated, id, edits);
                output.Append(Encoding.UTF8.GetString(input, copied, start - copied));
                output.Append(updated, 1, updated.Length - 2);
                copied = end;
            }
            if (found.Count != batch.Count) throw new JsonException("部分物品模板不存在，已取消批量修改。");
            output.Append(Encoding.UTF8.GetString(input, copied, input.Length - copied));
            return output.ToString();
        }

        // ---------- mod 物品字段读写 ----------

        /// <summary>在指定对象范围内改/插入字段。</summary>
        private static string SetFieldInObjectRange(string text, int objStart, int objEnd, string field, double value, bool asString)
        {
            string literal = Format(value);
            if (asString) literal = "\"" + literal + "\"";

            int vs, vl;
            bool isStr;
            if (TryGetFieldRangeFromObject(text, objStart, objEnd, field, out vs, out vl, out isStr))
                return text.Remove(vs, vl).Insert(vs, (isStr ? Format(value) : Format(value)));

            int insertAt = objStart + 1;
            bool empty = true;
            for (int i = objStart + 1; i < objEnd; i++)
            {
                if (!char.IsWhiteSpace(text[i])) { empty = false; break; }
            }

            string payload = (empty ? "" : " ") + "\"" + field + "\": " + literal + (empty ? " " : ",");
            if (empty) payload = "\"" + field + "\": " + literal + " ";
            return text.Insert(insertAt, payload + (empty ? "" : "\n" + IndentOf(text, objStart)));
        }

        /// <summary>MGMod 格式（{ items: { newId, cloneId, _props } }）改字段。</summary>
        public static string SetMgItemField(string text, string field, double value, bool asString)
        {
            int rootStart = text.IndexOf('{');
            if (rootStart < 0) throw new InvalidOperationException("MGMod 文件格式错误");
            int rootEnd = MatchBrace(text, rootStart);
            if (rootEnd < 0) throw new InvalidOperationException("MGMod 文件括号不匹配");

            int itemsStart, itemsEnd;
            if (!TryFindChildObject(text, rootStart, rootEnd, "items", out itemsStart, out itemsEnd))
                throw new InvalidOperationException("MGMod 文件缺少 items");

            int propsStart, propsEnd;
            if (!TryFindChildObject(text, itemsStart, itemsEnd, "_props", out propsStart, out propsEnd))
                throw new InvalidOperationException("MGMod 文件缺少 items._props");

            if (IsNestedPath(field))
                return SetPathInObjectRange(text, propsStart, propsEnd, field, value, asString);
            return SetFieldInObjectRange(text, propsStart, propsEnd, field, value, asString);
        }

        public static bool TryReadMgField(string text, string field, out double value)
        {
            value = 0;
            int rootStart = text.IndexOf('{');
            if (rootStart < 0) return false;
            int rootEnd = MatchBrace(text, rootStart);
            if (rootEnd < 0) return false;

            int itemsStart, itemsEnd, propsStart, propsEnd;
            if (!TryFindChildObject(text, rootStart, rootEnd, "items", out itemsStart, out itemsEnd)) return false;
            if (!TryFindChildObject(text, itemsStart, itemsEnd, "_props", out propsStart, out propsEnd)) return false;

            int vs, vl;
            bool isStr;
            if (!TryGetFieldRangeFromObject(text, propsStart, propsEnd, field, out vs, out vl, out isStr)) return false;
            return double.TryParse(text.Substring(vs, vl), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>读取指定对象范围内的路径数值（如 Cartridges[0]._max_count）。</summary>
        private static bool TryReadPathInObjectRange(string text, int objStart, int objEnd, string path, out double value)
        {
            value = 0;
            var segs = path.Split('.');
            int curStart = objStart, curEnd = objEnd;

            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                int index = -1;
                int lb = seg.IndexOf('[');
                if (lb >= 0)
                {
                    int rb = seg.IndexOf(']', lb);
                    if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                    seg = seg.Substring(0, lb);
                }

                if (i == segs.Length - 1 && index < 0)
                {
                    int vs, vl;
                    bool isStr;
                    if (!TryGetFieldRangeFromObject(text, curStart, curEnd, seg, out vs, out vl, out isStr)) return false;
                    return double.TryParse(text.Substring(vs, vl), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                }

                int vs2, ve2;
                if (!TryFindKeyValue(text, curStart, curEnd, seg, out vs2, out ve2)) return false;
                if (index >= 0)
                {
                    int es, ee;
                    if (!TryGetArrayElement(text, vs2, ve2, index, out es, out ee)) return false;
                    curStart = es;
                    curEnd = ee;
                }
                else
                {
                    if (text[vs2] != '{') return false;
                    int e2 = MatchBrace(text, vs2);
                    if (e2 < 0) return false;
                    curStart = vs2;
                    curEnd = e2;
                }
            }
            return false;
        }

        /// <summary>读取 SPT mod 物品 overrideProperties 里的路径字段值。</summary>
        public static bool TryReadOverrideFieldPath(string text, string itemId, string path, out double value)
        {
            value = 0;
            int objStart, objEnd;
            if (!TryFindTopLevelObject(text, itemId, out objStart, out objEnd)) return false;
            int opStart, opEnd;
            if (!TryFindChildObject(text, objStart, objEnd, "overrideProperties", out opStart, out opEnd)) return false;
            return TryReadPathInObjectRange(text, opStart, opEnd, path, out value);
        }

        /// <summary>读取 MGMod 物品 items._props 里的路径字段值。</summary>
        public static bool TryReadMgFieldPath(string text, string path, out double value)
        {
            value = 0;
            int rootStart = text.IndexOf('{');
            if (rootStart < 0) return false;
            int rootEnd = MatchBrace(text, rootStart);
            if (rootEnd < 0) return false;
            int itemsStart, itemsEnd, propsStart, propsEnd;
            if (!TryFindChildObject(text, rootStart, rootEnd, "items", out itemsStart, out itemsEnd)) return false;
            if (!TryFindChildObject(text, itemsStart, itemsEnd, "_props", out propsStart, out propsEnd)) return false;
            return TryReadPathInObjectRange(text, propsStart, propsEnd, path, out value);
        }

        /// <summary>在指定对象范围内按路径改字段（如 Cartridges[0]._max_count）；路径必须已存在。</summary>
        private static string SetPathInObjectRange(string text, int objStart, int objEnd, string path, double value, bool asString)
        {
            var segs = path.Split('.');
            int curStart = objStart, curEnd = objEnd;

            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                int index = -1;
                int lb = seg.IndexOf('[');
                if (lb >= 0)
                {
                    int rb = seg.IndexOf(']', lb);
                    if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                    seg = seg.Substring(0, lb);
                }

                if (i == segs.Length - 1 && index < 0)
                {
                    int kvs, kve;
                    if (!TryFindKeyValue(text, curStart, curEnd, seg, out kvs, out kve))
                        throw new InvalidOperationException("字段不存在于该对象：" + path);
                    return SetFieldInObjectRange(text, curStart, curEnd, seg, value, asString);
                }

                int vs, ve;
                if (!TryFindKeyValue(text, curStart, curEnd, seg, out vs, out ve))
                    throw new InvalidOperationException("路径不存在：" + path);

                if (index >= 0)
                {
                    int es, ee;
                    if (!TryGetArrayElement(text, vs, ve, index, out es, out ee))
                        throw new InvalidOperationException("数组元素不存在：" + path);
                    curStart = es;
                    curEnd = ee;
                }
                else
                {
                    if (text[vs] != '{') throw new InvalidOperationException("路径不是对象：" + path);
                    int e2 = MatchBrace(text, vs);
                    if (e2 < 0) throw new InvalidOperationException("路径括号不匹配：" + path);
                    curStart = vs;
                    curEnd = e2;
                }
            }
            throw new InvalidOperationException("路径解析失败：" + path);
        }

        /// <summary>完整模板 mod 物品（{ item:{_id,_props} } 或 { &lt;id&gt;:{_id,_props} }）改字段。</summary>
        public static string SetFullTemplateField(string text, string itemId, string field, double value, bool asString)
        {
            int rootStart = text.IndexOf('{');
            if (rootStart < 0) throw new InvalidOperationException("模板文件格式错误");
            int rootEnd = MatchBrace(text, rootStart);
            if (rootEnd < 0) throw new InvalidOperationException("模板文件括号不匹配");

            int tplStart = -1, tplEnd = -1;
            int itemStart, itemEnd;

            // 形态 A：{ "item": { "_id": ..., "_props": ... } }
            if (TryFindChildObject(text, rootStart, rootEnd, "item", out itemStart, out itemEnd))
            {
                tplStart = itemStart;
                tplEnd = itemEnd;
            }
            else
            {
                // 形态 B：根对象直接是模板（带 "_id" 与 "_props"）
                int keyPos;
                int propsStart, propsEnd;
                if (TryFindTopLevelKey(text, rootStart, rootEnd, "_id", out keyPos) &&
                    TryFindChildObject(text, rootStart, rootEnd, "_props", out propsStart, out propsEnd))
                {
                    tplStart = rootStart;
                    tplEnd = rootEnd;
                }
                // 形态 C：{ "<id>": { "_id":..., "_props":... } }
                else if (TryFindChildObject(text, rootStart, rootEnd, itemId, out itemStart, out itemEnd))
                {
                    tplStart = itemStart;
                    tplEnd = itemEnd;
                }
            }

            if (tplStart < 0) throw new InvalidOperationException("模板文件里找不到物品 " + itemId);

            int ps, pe;
            if (!TryFindChildObject(text, tplStart, tplEnd, "_props", out ps, out pe))
                throw new InvalidOperationException("物品缺少 _props");

            if (IsNestedPath(field))
                return SetPathInObjectRange(text, ps, pe, field, value, asString);
            return SetFieldInObjectRange(text, ps, pe, field, value, asString);
        }

        /// <summary>读取完整模板 mod 物品的 _props 数值字段（支持嵌套路径）。</summary>
        public static bool TryReadFullTemplateField(string text, string itemId, string path, out double value)
        {
            value = 0;
            int rootStart = text.IndexOf('{');
            if (rootStart < 0) return false;
            int rootEnd = MatchBrace(text, rootStart);
            if (rootEnd < 0) return false;

            int tplStart = -1, tplEnd = -1;
            int itemStart, itemEnd;
            if (TryFindChildObject(text, rootStart, rootEnd, "item", out itemStart, out itemEnd))
            {
                tplStart = itemStart;
                tplEnd = itemEnd;
            }
            else
            {
                int keyPos, propsStart, propsEnd;
                if (TryFindTopLevelKey(text, rootStart, rootEnd, "_id", out keyPos) &&
                    TryFindChildObject(text, rootStart, rootEnd, "_props", out propsStart, out propsEnd))
                {
                    tplStart = rootStart;
                    tplEnd = rootEnd;
                }
                else if (TryFindChildObject(text, rootStart, rootEnd, itemId, out itemStart, out itemEnd))
                {
                    tplStart = itemStart;
                    tplEnd = itemEnd;
                }
            }
            if (tplStart < 0) return false;

            int ps, pe;
            if (!TryFindChildObject(text, tplStart, tplEnd, "_props", out ps, out pe)) return false;

            if (IsNestedPath(path))
            {
                var segs = path.Split('.');
                int curStart = ps, curEnd = pe;
                for (int i = 0; i < segs.Length; i++)
                {
                    string seg = segs[i];
                    int index = -1;
                    int lb = seg.IndexOf('[');
                    if (lb >= 0)
                    {
                        int rb = seg.IndexOf(']', lb);
                        if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                        seg = seg.Substring(0, lb);
                    }

                    if (i == segs.Length - 1 && index < 0)
                    {
                        int vs, vl;
                        bool isStr;
                        if (!TryGetFieldRangeFromObject(text, curStart, curEnd, seg, out vs, out vl, out isStr)) return false;
                        return double.TryParse(text.Substring(vs, vl), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                    }

                    int vs2, ve2;
                    if (!TryFindKeyValue(text, curStart, curEnd, seg, out vs2, out ve2)) return false;
                    if (index >= 0)
                    {
                        int es, ee;
                        if (!TryGetArrayElement(text, vs2, ve2, index, out es, out ee)) return false;
                        curStart = es; curEnd = ee;
                    }
                    else
                    {
                        if (text[vs2] != '{') return false;
                        int e2 = MatchBrace(text, vs2);
                        if (e2 < 0) return false;
                        curStart = vs2; curEnd = e2;
                    }
                }
                return false;
            }

            int fvs, fvl;
            bool isS;
            if (!TryGetFieldRangeFromObject(text, ps, pe, path, out fvs, out fvl, out isS)) return false;
            return double.TryParse(text.Substring(fvs, fvl), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>改写 mod 自定义物品文件里的 overrideProperties 字段（存在则替换，不存在则插入）。</summary>
        public static string SetOverrideField(string text, string itemId, string field, double value, bool asString)
        {
            int objStart, objEnd;
            if (!TryFindTopLevelObject(text, itemId, out objStart, out objEnd))
                throw new InvalidOperationException("mod 文件里找不到物品 " + itemId);

            int opStart, opEnd;
            if (!TryFindChildObject(text, objStart, objEnd, "overrideProperties", out opStart, out opEnd))
                throw new InvalidOperationException("物品 " + itemId + " 没有 overrideProperties");

            // 嵌套路径（如 Cartridges[0]._max_count）：只能改 overrideProperties 里已有的数组字段
            if (field.IndexOf('[') >= 0)
            {
                return SetPathInObjectRange(text, opStart, opEnd, field, value, asString);
            }

            string literal = Format(value);
            if (asString) literal = "\"" + literal + "\"";

            int keyPos;
            if (TryFindTopLevelKey(text, opStart, opEnd, field, out keyPos))
            {
                int vs, vl;
                bool isStr;
                if (!TryGetFieldRangeFromObject(text, opStart, opEnd, field, out vs, out vl, out isStr))
                    throw new InvalidOperationException("字段定位失败：" + field);
                return text.Remove(vs, vl).Insert(vs, (isStr ? Format(value) : Format(value)));
            }

            // 不存在 → 插入到 overrideProperties 对象开头
            int insertAt = opStart + 1;
            bool empty = true;
            for (int i = opStart + 1; i < opEnd; i++)
            {
                if (!char.IsWhiteSpace(text[i])) { empty = false; break; }
            }

            string payload = (empty ? "" : " ") + "\"" + field + "\": " + literal + (empty ? " " : ",");
            if (empty) payload = "\"" + field + "\": " + literal + " ";

            // 保留原缩进风格：若 overrideProperties 后面紧跟换行，则在值后补换行
            return text.Insert(insertAt, payload + (empty ? "" : "\n" + IndentOf(text, opStart)));
        }

        private static string IndentOf(string text, int pos)
        {
            int lineStart = text.LastIndexOf('\n', Math.Max(0, pos - 1));
            if (lineStart < 0) return "";
            int i = lineStart + 1;
            var sb = new StringBuilder();
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) { sb.Append(text[i]); i++; }
            return sb.ToString() + "  ";
        }

        private static bool TryGetFieldRangeFromObject(string text, int objStart, int objEnd, string field,
            out int valueStart, out int valueLength, out bool isString)
        {
            valueStart = -1; valueLength = 0; isString = false;
            int vs, ve;
            if (!TryFindKeyValue(text, objStart, objEnd, field, out vs, out ve)) return false;

            if (text[vs] == '"')
            {
                int close = text.IndexOf('"', vs + 1);
                if (close < 0) return false;
                valueStart = vs + 1;
                valueLength = close - vs - 1;
                isString = true;
                return valueLength > 0;
            }

            int p = vs;
            while (p <= ve && IsNumberChar(text[p])) p++;
            if (p == vs) return false;
            valueStart = vs;
            valueLength = p - vs;
            return true;
        }

        /// <summary>读取 mod 物品 overrideProperties 里的数值（不存在返回 false）。</summary>
        public static bool TryReadOverrideField(string text, string itemId, string field, out double value)
        {
            value = 0;
            int objStart, objEnd;
            if (!TryFindTopLevelObject(text, itemId, out objStart, out objEnd)) return false;

            int opStart, opEnd;
            if (!TryFindChildObject(text, objStart, objEnd, "overrideProperties", out opStart, out opEnd)) return false;

            int vs, vl;
            bool isStr;
            if (!TryGetFieldRangeFromObject(text, opStart, opEnd, field, out vs, out vl, out isStr)) return false;
            return double.TryParse(text.Substring(vs, vl), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>读取某个对象内字段是否是字符串形式（用于与游戏反序列化类型保持一致）。</summary>
        public static bool FieldIsString(string text, string itemId, string field)
        {
            int s, l;
            bool isStr;
            return TryGetFieldRange(text, itemId, field, out s, out l, out isStr) && isStr;
        }

        /// <summary>按路径取值（供校验用），支持 Cartridges[0]._max_count 这种写法。</summary>
        private static bool TryGetByPath(JsonElement root, string path, out JsonElement value)
        {
            value = root;
            foreach (var rawSeg in path.Split('.'))
            {
                string seg = rawSeg;
                int index = -1;

                int lb = seg.IndexOf('[');
                if (lb >= 0)
                {
                    int rb = seg.IndexOf(']', lb);
                    if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                    seg = seg.Substring(0, lb);
                }

                JsonElement next;
                if (!value.TryGetProperty(seg, out next)) return false;
                value = next;

                if (index >= 0)
                {
                    if (value.ValueKind != JsonValueKind.Array || index >= value.GetArrayLength()) return false;
                    value = value[index];
                }
            }
            return true;
        }

        /// <summary>整体校验：能被解析，且目标字段值等于期望值（数字/字符串两种写法都接受）。</summary>
        public static void Validate(string text, string itemId, IDictionary<string, double> expected)
        {
            using (var doc = JsonDocument.Parse(text))
            {
                JsonElement item;
                if (!doc.RootElement.TryGetProperty(itemId, out item))
                    throw new InvalidOperationException("校验失败：找不到物品 " + itemId);
                JsonElement props;
                if (!item.TryGetProperty("_props", out props))
                    throw new InvalidOperationException("校验失败：物品缺少 _props");
                foreach (var kv in expected)
                {
                    JsonElement f;
                    if (!TryGetByPath(props, kv.Key, out f))
                        throw new InvalidOperationException("校验失败：缺少字段 " + kv.Key);

                    double got;
                    bool ok;
                    if (f.ValueKind == JsonValueKind.Number) { got = f.GetDouble(); ok = true; }
                    else if (f.ValueKind == JsonValueKind.String)
                        ok = double.TryParse(f.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out got);
                    else { got = double.NaN; ok = false; }

                    if (!ok || Math.Abs(got - kv.Value) > 1e-9)
                        throw new InvalidOperationException(string.Format("校验失败：{0} 期望 {1} 实际 {2}", kv.Key, kv.Value, f.ToString()));
                }
            }
        }
    }
}
