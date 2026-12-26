using System.Text.RegularExpressions;

namespace Itachi.Core.Mind;

/// <summary>Brazilian Portuguese: how it is recognised, and the few fixed sentences ITACHI says by itself.</summary>
public static class Portuguese
{
    // Words that no English or Hinglish sentence would use.
    static readonly HashSet<string> Sure = ["não", "você", "voce", "crie", "criar", "abra", "feche", "arquivo", "pasta", "obrigado", "obrigada", "então", "faça", "quero", "preciso", "sim", "pare", "olá", "meu", "minha", "isso", "esse", "essa", "autorizo", "desfaz", "desfazer", "oi"];
    // Words that only count in pairs.
    static readonly HashSet<string> Likely = ["uma", "para", "com", "que", "como", "pode", "por", "favor", "está", "tudo", "qual", "quando", "onde", "bom", "boa", "dia", "faz", "abre", "mude", "aqui", "hoje", "agora"];

    public static bool Is(string text)
    {
        var s = text.ToLowerInvariant();
        var words = s.Split([' ', ',', '.', '?', '!', ';', ':', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return words.Any(Sure.Contains) || words.Count(Likely.Contains) >= 2 || Regex.IsMatch(s, "[ãõ]|ção|ções");
    }

    public static string Say(string english) => english switch
    {
        "Stopped." => "Parei.",
        "I worked on it but have nothing useful to say." => "Trabalhei nisso, mas não tenho nada útil para dizer.",
        "I haven't done that. I couldn't turn it into an action, so please say it more directly." => "Ainda não fiz isso. Não consegui transformar o pedido em uma ação; diga de um jeito mais direto.",
        "That needs my thinking model, and none is available right now. You can set one up in settings, under AI. Direct commands still work." => "Para isso preciso do modelo de IA, e nenhum está disponível agora. Configure um na aba AI. Os comandos diretos continuam funcionando.",
        _ when english.StartsWith("I couldn't do that. ") => "Não consegui fazer isso. " + english[20..],
        _ => english,
    };
}
