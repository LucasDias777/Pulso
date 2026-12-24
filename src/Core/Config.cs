using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Pulso
{
    enum Mostrar { Sempre, AoPassar, Oculto }
    enum Borda { Direita, Esquerda, Cima, Baixo }
    enum AnelSemanal { Desligado, Dentro, Fora }
    enum Tema { Sistema, Escuro, Claro }
    enum Estilo { Capsula, Vidro, Orbita, Placar }

    // Preferências em %APPDATA%\Pulso\config.json. Nada de credencial aqui.
    class Config
    {
        public Estilo Estilo = Estilo.Capsula;   // o desenho da cápsula (NotchJanela.Estilos.cs); só a forma muda
        public Mostrar Mostrar = Mostrar.Sempre;
        public Borda Borda = Borda.Direita;
        public Dictionary<string, double> Posicao = new Dictionary<string, double>(); // fração 0..1 ao longo de cada borda
        public string Monitor;              // \\.\DISPLAY2; nulo = principal
        public double Tamanho = 0.8;        // 0.8 | 1 | 1.25
        public Tema Tema = Tema.Escuro;
        public AnelSemanal AnelSemanal = AnelSemanal.Desligado;
        public bool CorGradual;             // falso = degraus (verde/amarelo/vermelho)
        public double LimiteAtencao = 0.5;
        public double LimiteCritico = 0.7;
        public List<string> Ativos = new List<string> { "claude", "codex" }; // provedores com anel, na ordem do notch
        public string AntigravityLeitura = "automatico";   // automatico | 5h | semana
        public string AntigravityModelos = "gemini";       // gemini | claude-gpt
        public bool IconeBandeja = true;
        public bool IniciarComWindows = true;
        public bool AvisoRenovacao = true;
        public bool AvisoLimite = true;     // aviso ao passar de 80% e 95%
        public bool Atalho = true;          // atalho global mostra/oculta o notch
        public uint AtalhoMods = Atalhos.PadraoMods;   // Ctrl/Alt/Shift/Win (flags do RegisterHotKey)
        public int AtalhoTecla = Atalhos.PadraoTecla;  // tecla virtual (padrão Y)
        public string AtalhoTexto { get { return Atalhos.Texto(AtalhoMods, AtalhoTecla); } }
        public bool Estimativa = true;      // move o medidor do Claude entre leituras exatas
        public bool AvisoSessaoFim = true;     // cartão quando uma sessão termina o turno
        public bool AvisoSessaoEspera = true;  // cartão quando uma sessão para esperando você
        public bool AvisoRitmo = true;         // cartão quando, no ritmo atual, a sessão de 5h acaba antes de renovar
        public bool ProjetosNoCartao = true;   // cartão mostra quanto da sessão de 5h veio de cada projeto
        public bool SomAvisos = true;
        public bool RitmoDiario;               // anel do Claude mostra o ritmo do dia (cota semanal ÷ 7)
        public bool AnelTracejado;             // anel semanal tracejado
        public bool CapsulaAdaptavel;          // cápsula recolhida muda de cor conforme o fundo
        public bool Arrastavel;                // pontinhos/engrenagem/Alt movem o notch; desligado, fica travado onde foi deixado
        public string Idioma = "pt";           // pt | en | es (Idioma.Codigos)
        // Quem já tinha a chave da API num arquivo de texto (~/.secrets/anthropic.key) e quer deixá-la lá: o Pulso para
        // de oferecer "Proteger a chave…" e trata a conta como configurada. Não tem botão: liga-se aqui no config.json.
        // É só a escolha; a chave nunca fica neste arquivo
        public bool ChaveDaApiNoArquivo;
        // Claude Code achado dentro do WSL (ver ClaudeLocal): a distro, a pasta do usuário nela e a última vez em que ele foi
        // visto em uso. Sem botão: o Pulso anota sozinho, para a próxima abertura saber onde ler mesmo com a distro desligada
        public string ClaudeWslDistro, ClaudeWslHome;
        public DateTime ClaudeWslVisto = DateTime.MinValue;
        public List<RegraLimite> Limites = new List<RegraLimite>(); // aba Limites: onde o Claude Code e o Codex param sozinhos

        public static Config Atual = new Config();

        public static void Carregar()
        {
            var c = new Config();
            try
            {
                if (File.Exists(Caminhos.Config))
                {
                    var o = Json.Parse(File.ReadAllText(Caminhos.Config));
                    c.Estilo = Enum<Estilo>(Json.Str(o, "estilo"), c.Estilo);
                    c.Mostrar = Enum<Mostrar>(Json.Str(o, "mostrar"), c.Mostrar);
                    c.Borda = Enum<Borda>(Json.Str(o, "borda"), c.Borda);
                    var pos = Json.Obj(o, "posicao");
                    if (pos != null)
                        foreach (var kv in pos)
                        {
                            double? v = Json.Num(pos, kv.Key);
                            if (v.HasValue) c.Posicao[kv.Key] = Math.Max(0, Math.Min(1, v.Value));
                        }
                    c.Monitor = Json.Str(o, "monitor");
                    c.Tamanho = Limitar(Json.Num(o, "tamanho") ?? c.Tamanho, 0.6, 1.6);
                    c.Tema = Enum<Tema>(Json.Str(o, "tema"), c.Tema);
                    c.AnelSemanal = Enum<AnelSemanal>(Json.Str(o, "anelSemanal"), c.AnelSemanal);
                    c.CorGradual = Json.Bool(o, "corGradual") ?? c.CorGradual;
                    c.LimiteAtencao = Limitar(Json.Num(o, "limiteAtencao") ?? c.LimiteAtencao, 0.01, 0.99);
                    c.LimiteCritico = Limitar(Json.Num(o, "limiteCritico") ?? c.LimiteCritico, c.LimiteAtencao + 0.01, 1);
                    var ativos = Json.Arr(o, "ativos");
                    if (ativos != null) c.Ativos = ativos.Select(x => x as string).Where(x => x != null && Catalogo.Existe(x)).Distinct().ToList();
                    else
                    {
                        // Configuração antiga (só Claude e Codex)
                        c.Ativos = new List<string>();
                        if (Json.Bool(o, "claude") != false) c.Ativos.Add("claude");
                        if (Json.Bool(o, "codex") != false) c.Ativos.Add("codex");
                    }
                    c.AntigravityLeitura = Json.Str(o, "antigravityLeitura") ?? c.AntigravityLeitura;
                    c.AntigravityModelos = Json.Str(o, "antigravityModelos") ?? c.AntigravityModelos;
                    c.IconeBandeja = Json.Bool(o, "iconeBandeja") ?? c.IconeBandeja;
                    c.IniciarComWindows = Json.Bool(o, "iniciarComWindows") ?? c.IniciarComWindows;
                    c.AvisoRenovacao = Json.Bool(o, "avisoRenovacao") ?? c.AvisoRenovacao;
                    c.AvisoLimite = Json.Bool(o, "avisoLimite") ?? c.AvisoLimite;
                    c.Atalho = Json.Bool(o, "atalho") ?? c.Atalho;
                    double? am = Json.Num(o, "atalhoMods"), at = Json.Num(o, "atalhoTecla");
                    if (am.HasValue && at.HasValue && Atalhos.Valida((uint)am.Value, (System.Windows.Forms.Keys)(int)at.Value)) { c.AtalhoMods = (uint)am.Value; c.AtalhoTecla = (int)at.Value; }
                    c.Estimativa = Json.Bool(o, "estimativa") ?? c.Estimativa;
                    c.AvisoSessaoFim = Json.Bool(o, "avisoSessaoFim") ?? c.AvisoSessaoFim;
                    c.AvisoSessaoEspera = Json.Bool(o, "avisoSessaoEspera") ?? c.AvisoSessaoEspera;
                    c.AvisoRitmo = Json.Bool(o, "avisoRitmo") ?? c.AvisoRitmo;
                    c.ProjetosNoCartao = Json.Bool(o, "projetosNoCartao") ?? c.ProjetosNoCartao;
                    c.SomAvisos = Json.Bool(o, "somAvisos") ?? c.SomAvisos;
                    c.RitmoDiario = Json.Bool(o, "ritmoDiario") ?? c.RitmoDiario;
                    c.AnelTracejado = Json.Bool(o, "anelTracejado") ?? c.AnelTracejado;
                    c.CapsulaAdaptavel = Json.Bool(o, "capsulaAdaptavel") ?? c.CapsulaAdaptavel;
                    c.Arrastavel = Json.Bool(o, "arrastavel") ?? c.Arrastavel;
                    c.Idioma = Json.Str(o, "idioma") ?? c.Idioma;
                    c.ChaveDaApiNoArquivo = Json.Bool(o, "chaveDaApiNoArquivo") ?? c.ChaveDaApiNoArquivo;
                    c.ClaudeWslDistro = Json.Str(o, "claudeWslDistro");
                    c.ClaudeWslHome = Json.Str(o, "claudeWslHome");
                    DateTime visto;
                    if (DateTime.TryParse(Json.Str(o, "claudeWslVisto"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out visto)) c.ClaudeWslVisto = visto.ToUniversalTime();
                    var limites = Json.Arr(o, "limites");
                    if (limites != null) c.Limites = limites.SelectMany(RegraLimite.Ler).Where(r => Pulso.Limites.Provedores.Contains(r.Provedor)).ToList();
                }
            }
            catch (Exception e) { Log.Erro("ler config", e); }
            if (c.Ativos.Count == 0) c.Ativos.Add("claude"); // a cápsula nunca fica vazia
            if (c.Mostrar == Mostrar.Oculto) c.IconeBandeja = true; // sem notch e sem bandeja não haveria como voltar
            Atual = c;
        }

        public void Salvar()
        {
            try
            {
                var pos = new Dictionary<string, object>();
                foreach (var kv in Posicao) pos[kv.Key] = kv.Value;
                var o = new Dictionary<string, object>
                {
                    { "estilo", Estilo.ToString() },
                    { "mostrar", Mostrar.ToString() },
                    { "borda", Borda.ToString() },
                    { "posicao", pos },
                    { "monitor", Monitor },
                    { "tamanho", Tamanho },
                    { "tema", Tema.ToString() },
                    { "anelSemanal", AnelSemanal.ToString() },
                    { "corGradual", CorGradual },
                    { "limiteAtencao", LimiteAtencao },
                    { "limiteCritico", LimiteCritico },
                    { "ativos", Ativos.ToArray() },
                    { "antigravityLeitura", AntigravityLeitura },
                    { "antigravityModelos", AntigravityModelos },
                    { "iconeBandeja", IconeBandeja },
                    { "iniciarComWindows", IniciarComWindows },
                    { "avisoRenovacao", AvisoRenovacao },
                    { "avisoLimite", AvisoLimite },
                    { "atalho", Atalho },
                    { "atalhoMods", (long)AtalhoMods },
                    { "atalhoTecla", AtalhoTecla },
                    { "estimativa", Estimativa },
                    { "avisoSessaoFim", AvisoSessaoFim },
                    { "avisoSessaoEspera", AvisoSessaoEspera },
                    { "avisoRitmo", AvisoRitmo },
                    { "projetosNoCartao", ProjetosNoCartao },
                    { "somAvisos", SomAvisos },
                    { "ritmoDiario", RitmoDiario },
                    { "anelTracejado", AnelTracejado },
                    { "capsulaAdaptavel", CapsulaAdaptavel },
                    { "arrastavel", Arrastavel },
                    { "idioma", Idioma },
                    { "chaveDaApiNoArquivo", ChaveDaApiNoArquivo },
                    { "claudeWslDistro", ClaudeWslDistro },
                    { "claudeWslHome", ClaudeWslHome },
                    { "claudeWslVisto", ClaudeWslVisto == DateTime.MinValue ? null : ClaudeWslVisto.ToString("o", CultureInfo.InvariantCulture) },
                    { "limites", Limites.Select(r => (object)r.ParaJson()).ToArray() },
                };
                Caminhos.GravarAtomico(Caminhos.Config, Json.Write(o));
            }
            catch (Exception e) { Log.Erro("salvar config", e); }
        }

        public double PosicaoNaBorda
        {
            // A posição salva de cada borda vale com o Arrastável ligado ou não: desligar só trava a cápsula onde ela
            // está e esconde os pontinhos. Borda que nunca foi arrastada fica no meio
            get { double v; return Posicao.TryGetValue(Borda.ToString(), out v) ? v : 0.5; }
            set { Posicao[Borda.ToString()] = Math.Max(0, Math.Min(1, value)); }
        }

        public List<string> Provedores { get { return Ativos.Where(Catalogo.Existe).ToList(); } }

        public bool Ativo(string id) { return Ativos.Contains(id); }

        // Ligar põe o anel no fim da cápsula; desligar o último não vale (a cápsula nunca fica vazia)
        public void Ligar(string id, bool ligar)
        {
            if (ligar && !Ativos.Contains(id)) Ativos.Add(id);
            else if (!ligar && Ativos.Count > 1) Ativos.Remove(id);
        }

        static T Enum<T>(string s, T padrao) where T : struct
        {
            T v;
            return s != null && System.Enum.TryParse(s, true, out v) ? v : padrao;
        }

        static double Limitar(double v, double min, double max) { return Math.Max(min, Math.Min(max, v)); }
    }
}
