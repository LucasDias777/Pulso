using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Pulso
{
    // ---------------- A chave da API da Anthropic ----------------
    // A única credencial que o Pulso guarda, e só porque o dono a digita nas Configurações (pedido do dono, 09/12/2026).
    // Fica em ~/.claude-credito/chave.bin, cifrada pelo Windows (DPAPI) para o usuário: não abre em outra conta nem em
    // outro computador, e não é texto que um backup ou uma busca no disco leia. Quem a usa é o atalho claude-credito,
    // que a abre na hora de rodar uma tarefa. O Pulso só a lê para conferir com a Anthropic no momento em que é
    // digitada: ela nunca aparece na tela, no log, no config.json nem no estado salvo.
    static class CofreDaApi
    {
        // Entropia do DPAPI: a mesma no atalho (assets/claude-credito.ps1). Mudar aqui exige mudar lá
        static readonly byte[] Sal = Encoding.UTF8.GetBytes("Pulso/claude-credito/v1");

        public static string Pasta { get { return Path.Combine(Caminhos.Home, ".claude-credito"); } }
        static string Arquivo { get { return Path.Combine(Pasta, "chave.bin"); } }
        // Onde o atalho guardava a chave antes do cofre, em texto: quem já o usava continua funcionando, e a janela
        // da chave oferece mover para o cofre
        static string Antigo { get { return Path.Combine(Caminhos.Home, ".secrets", "anthropic.key"); } }

        public static bool Tem { get { return File.Exists(Arquivo); } }
        public static bool TemAntiga { get { return !Tem && File.Exists(Antigo); } }
        // A chave está no arquivo antigo e o dono escolheu deixá-la lá (Config.ChaveDaApiNoArquivo): vale como
        // configurada, e o Pulso não oferece movê-la nem troca o atalho que ele já usa
        public static bool MantidaNoArquivo { get { return TemAntiga && Config.Atual != null && Config.Atual.ChaveDaApiNoArquivo; } }

        public static void Guardar(string chave)
        {
            Directory.CreateDirectory(Pasta);
            byte[] claro = Encoding.UTF8.GetBytes(chave);
            try
            {
                byte[] cifrado = ProtectedData.Protect(claro, Sal, DataProtectionScope.CurrentUser);
                string tmp = Arquivo + ".tmp";
                File.WriteAllBytes(tmp, cifrado);
                if (File.Exists(Arquivo)) File.Replace(tmp, Arquivo, null);
                else File.Move(tmp, Arquivo);
            }
            finally { Array.Clear(claro, 0, claro.Length); }
        }

        public static void Apagar() { if (File.Exists(Arquivo)) File.Delete(Arquivo); }

        public static string LerAntiga()
        {
            try { return File.Exists(Antigo) ? File.ReadAllText(Antigo).Trim() : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void ApagarAntiga()
        {
            try { if (File.Exists(Antigo)) File.Delete(Antigo); }
            catch (IOException e) { Log.Erro("apagar a chave antiga em texto", e); }
            catch (UnauthorizedAccessException e) { Log.Erro("apagar a chave antiga em texto", e); }
        }

        // Nulo = tem cara de chave; senão, o que há de errado (em português, para o .T())
        public static string FormatoErrado(string chave)
        {
            if (string.IsNullOrEmpty(chave)) return "Cole a chave da API.";
            foreach (char c in chave) if (char.IsWhiteSpace(c) || c > 126) return "A chave não pode ter espaço nem quebra de linha: copie de novo.";
            if (!chave.StartsWith("sk-ant-", StringComparison.Ordinal)) return "Isso não parece uma chave da Anthropic: ela começa com sk-ant-.";
            if (chave.StartsWith("sk-ant-admin", StringComparison.Ordinal)) return "Essa é uma chave de administrador, que não roda tarefas. Use uma chave de API comum.";
            return null;
        }

        public enum Resposta { Valida, Recusada, SemResposta }

        static readonly HttpClient Http = NovoHttp();

        static HttpClient NovoHttp()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Pulso/1.0 (Windows)");
            return h;
        }

        // Pergunta à Anthropic se a chave vale, pela lista de modelos: é de graça e não gasta crédito. "motivo" só vem
        // quando não houve resposta (sem rede, servidor fora) e nunca contém a chave
        public static Resposta Conferir(string chave, out string motivo)
        {
            motivo = null;
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=1"))
                {
                    req.Headers.TryAddWithoutValidation("x-api-key", chave);
                    req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                    using (var resp = Http.SendAsync(req).Result)
                    {
                        int c = (int)resp.StatusCode;
                        if (resp.IsSuccessStatusCode) return Resposta.Valida;
                        if (c == 401 || c == 403) return Resposta.Recusada;
                        motivo = "HTTP " + c.ToString(CultureInfo.InvariantCulture);
                        return Resposta.SemResposta;
                    }
                }
            }
            catch (Exception e)
            {
                while (e.InnerException != null) e = e.InnerException;
                motivo = e.Message;
                return Resposta.SemResposta;
            }
        }
    }

    // ---------------- O ciclo do crédito ----------------
    // ~/.claude-credito/config.json, que o atalho também lê: o dia do mês em que o crédito renova e, só quando o dono
    // informa, o valor por ciclo. Sem valor, vale o do plano do Claude (ver ApiAnthropic.CreditoDoPlano).
    static class CicloDaApi
    {
        static string Arquivo { get { return Path.Combine(CofreDaApi.Pasta, "config.json"); } }

        public static void Ler(out double? credito, out int dia)
        {
            credito = null; dia = 1;
            try
            {
                if (!File.Exists(Arquivo)) return;
                var c = Json.Parse(Caminhos.LerCompartilhado(Arquivo).TrimStart('﻿'));
                double? v = Json.Num(c, "credito_usd");
                if (v.HasValue && v.Value > 0) credito = v.Value;
                double? d = Json.Num(c, "dia_da_renovacao");
                if (d.HasValue && d.Value >= 1 && d.Value <= 28) dia = (int)d.Value;
            }
            catch (Exception e) { Log.Erro("ler o ciclo do crédito da API", e); }
        }

        public static void Gravar(double? credito, int dia)
        {
            Directory.CreateDirectory(CofreDaApi.Pasta);
            var o = new Dictionary<string, object> { { "dia_da_renovacao", Math.Max(1, Math.Min(28, dia)) } };
            if (credito.HasValue && credito.Value > 0) o["credito_usd"] = credito.Value;
            Caminhos.GravarAtomico(Arquivo, Json.Write(o));
        }
    }

    // ---------------- O atalho claude-credito ----------------
    // O gasto dos créditos não tem consulta na conta individual (só organização, com chave de administrador), então o
    // número do anel sai do registro que o atalho faz de cada tarefa. Por isso o Pulso instala o atalho junto com a
    // chave: ~/.local/bin/claude-credito.ps1 (o texto vem embutido no exe, de assets/claude-credito.ps1) e um .cmd ao
    // lado, para chamar pelo nome. A primeira linha do .ps1 traz a versão ("pulso-atalho: N"), e o Pulso troca o
    // arquivo quando a dele é mais nova. Um script de mesmo nome que não veio do Pulso é guardado antes, uma vez.
    static class AtalhoDaApi
    {
        static string Pasta { get { return Path.Combine(Caminhos.Home, ".local", "bin"); } }
        public static string Script { get { return Path.Combine(Pasta, "claude-credito.ps1"); } }
        static string Cmd { get { return Path.Combine(Pasta, "claude-credito.cmd"); } }

        static string Embutido()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("claude-credito.ps1"))
            {
                if (s == null) throw new InvalidOperationException("O atalho claude-credito não veio embutido neste Pulso.");
                using (var r = new StreamReader(s, Encoding.UTF8))
                    return r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
        }

        static int VersaoDe(string texto)
        {
            var m = Regex.Match(texto ?? "", @"^#\s*pulso-atalho:\s*(\d+)", RegexOptions.Multiline);
            return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }

        // Instala ou atualiza. Devolve o erro (em português, para o .T()) ou nulo
        public static string Instalar()
        {
            try
            {
                string novo = Embutido();
                Directory.CreateDirectory(Pasta);
                if (File.Exists(Script))
                {
                    string atual = File.ReadAllText(Script);
                    if (VersaoDe(atual) == 0)
                    {
                        string guardado = Script + ".antes-do-pulso";
                        if (!File.Exists(guardado)) File.Copy(Script, guardado);
                    }
                }
                // Com BOM: o Windows PowerShell 5.1 lê .ps1 sem BOM como ANSI
                File.WriteAllText(Script, novo, new UTF8Encoding(true));
                // -ExecutionPolicy Bypass vale só para este processo: sem ele, o Windows de fábrica recusa rodar .ps1
                File.WriteAllText(Cmd, "@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File \"%~dp0claude-credito.ps1\" %*\r\n", new ASCIIEncoding());
                return null;
            }
            catch (Exception e)
            {
                Log.Erro("instalar o atalho claude-credito", e);
                return "Não foi possível instalar o atalho claude-credito.";
            }
        }

        // Ao abrir o Pulso: com chave guardada, garante o atalho e o troca se este Pulso traz um mais novo
        public static void AtualizarSePreciso()
        {
            try
            {
                if (!CofreDaApi.Tem) return;
                if (File.Exists(Script) && VersaoDe(File.ReadAllText(Script)) >= VersaoDe(Embutido())) return;
                Instalar();
            }
            catch (Exception e) { Log.Erro("conferir o atalho claude-credito", e); }
        }
    }
}
