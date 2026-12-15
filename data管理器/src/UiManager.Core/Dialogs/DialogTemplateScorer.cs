namespace UiManager.Core.Dialogs;

/// <summary>
/// 在「逐字节闭合」的多个候选方言中挑语义最可信的解析结果。
///
/// 闭合只证明解析/重写自洽，不证明字段语义正确：例如经典模板若按 id=4 字节解析，
/// class 的 0xFFFF 会被吃掉、title 变空，写回仍然逐字节相同。评分从以下维度纠偏：
/// - 控件 id 是否重复/落入 0xFFFE/0xFFFF 异常区；
/// - class 是否为标准序数（0x80..0x85）或已知窗口类，字符串是否含控制字符；
/// - title 是否可读（控制字符/替换符）；
/// - 字体块是否给出非空且可读的 typeface（Compact 与 Always 长度常常相同）。
/// </summary>
public static class DialogTemplateScorer
{
    public static double Score(DialogTemplate template)
    {
        double score = 0;
        var ids = new HashSet<uint>();

        foreach (var item in template.Items)
        {
            var kind = DialogControlClassifier.Classify(item.ClassName, out _);
            score += kind switch
            {
                DialogControlKind.Default or DialogControlKind.Custom => 0,
                DialogControlKind.Unknown => -3,
                _ => 2
            };

            if (!item.ClassName.IsEmpty && !item.ClassName.IsOrdinal)
            {
                string className = item.ClassName.Text;
                if (HasControl(className)) score -= 2;
            }

            if (!ids.Add(item.Id)) score -= 4;
            if (item.Id == 0xFFFF || item.Id >= 0xFFFE0000) score -= 3;
            if (item.Cx > 0 && item.Cy > 0) score += 0.5;

            if (!item.Title.IsEmpty && !item.Title.IsOrdinal)
            {
                string title = item.Title.Text;
                if (HasControl(title)) score -= 1;
                else if (title.Length > 0) score += 0.2;
            }
        }

        if (template.HasFontBlock)
        {
            string face = template.TypeFace.Text;
            if (face.Length > 0 && !HasControl(face)) score += 3;
            else if (face.Length == 0) score -= 1;
        }

        return score;
    }

    private static bool HasControl(string text)
    {
        int controls = text.Count(ch => ch < 0x20 && ch != '\t');
        int replacement = text.Count(ch => ch == '\uFFFD');
        return controls > 0 || replacement > 0;
    }
}