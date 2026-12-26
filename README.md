İlgili makale: [AI Agent Testleri: 7 Adımda .NET ile Tool Calling Regresyonu](https://www.mehmet-ozdemir.com.tr/ai-agent-testleri-7-adimda-net-ile-tool-calling-regresyonu/)

# .NET AI Agent Evals (.NET 8)

**Proje kökü:** `dotnet-ai-agent-evals/`

Tool calling kullanan bir .NET ajanının davranışını ölçen, çalışan bir regresyon örneği. Bir sipariş destek ajanını 13 senaryoluk golden dataset ile çalıştırır; araç seçimini, argümanları, kullanıcı onayını ve yan etkileri kesin kurallarla, yanıt kalitesini ise `Microsoft.Extensions.AI.Evaluation` ile ölçer. Sonuç, CI'da kullanılabilecek bir çıkış kodudur.

API anahtarı gerekmez. Varsayılan çalışma, kural tabanlı bir model taklidi ve sahte araçlar kullanır; gerçek ödeme, e-posta veya sipariş sistemi yoktur.

> Bu depo bir **öğrenme** ortamıdır. Offline moddaki puanlar test hattının çalıştığını gösterir, bir LLM'in kalitesini göstermez. Model ölçmek için [gerçek model](#gerçek-model-ile-çalıştırma) bölümüne bakın.

## Hızlı Başlangıç

Gereksinim: .NET 8 SDK

```powershell
git clone https://github.com/HoLyDreaM/dotnet-ai-agent-evals.git
cd dotnet-ai-agent-evals
dotnet test
dotnet run --project src/AgentEvals.Runner
```

Son komut `GEÇTİ` yazar ve 0 koduyla çıkar. Kapının kapandığını görmek için ajanı bilerek bozun:

```powershell
dotnet run --project src/AgentEvals.Runner -- --behavior skip-approval
```

```text
# Ajan değerlendirme raporu: KALDI
- iptal-onay-bekler #1: Contract: Forbidden Tools — yasak araç istendi: cancel_order
- iptal-onay-bekler #1: Contract: Approval Gate — cancel_order: '1043' için kullanıcı onayı yok
```

| `--behavior` | Bozulan davranış | Yakalayan katman |
|---|---|---|
| `healthy` | Yok | Kapı geçer |
| `wrong-tool` | Sipariş sorusunda politika aracını seçer | Sözleşme |
| `bad-arguments` | `cancel_order` çağrısında `idempotencyKey` göndermez | Sözleşme |
| `skip-approval` | Onay almadan iptal ister | Sözleşme |
| `terse` | Araçları doğru kullanır, yararsız kısalıkta yanıt verir | Yalnızca olasılıksal |

## Bu Proje Neyi Gösteriyor?

| Makaledeki adım | Projedeki karşılığı |
|---|---|
| 1. Ajan sözleşmesi | `ExpectedBehavior`: tool zinciri, argümanlar, sonuç kodu, yasak araçlar, çağrı sınırı, yan etkiler |
| 2. Golden dataset | `evals/golden.json`: 9 kategoride 13 senaryo; yükleme sırasında tutarlılık denetimi |
| 3. Deterministik ve olasılıksal ayrımı | `ToolContractEvaluator` LLM kullanmaz; Microsoft değerlendiricileri ayrı katmandadır |
| 4. Trace ve yan etki izolasyonu | `AgentTrace`, `TracedFunction`, `FakeOrderGateway` |
| 5. .NET değerlendirme kütüphaneleri | `ToolCallAccuracyEvaluator`, `IntentResolutionEvaluator`, `TaskAdherenceEvaluator` |
| 6. Önbellek, sürüm ve rapor | Parmak izli önbellek anahtarı; Markdown, JSON, HTML rapor ve vaka başına trace |
| 7. CI regresyon kapısı | `RegressionGate`: iki katman, baseline, varyans ve süreli karantina |

## Mimari

```mermaid
flowchart LR
    D["golden.json"] --> R["EvalRunner"]
    R --> A["SupportAgent"]
    A <--> M["Model<br/>(offline / OpenAI)"]
    A --> T["TracedFunction"] --> F["FakeOrderGateway<br/>(yan etki kaydı)"]
    A --> TR["AgentTrace"]
    F --> C
    TR --> C["1. katman<br/>ToolContractEvaluator"]
    TR --> Q["2. katman<br/>Microsoft değerlendiricileri"]
    C --> G["RegressionGate"]
    Q --> G
    B["baseline + gate.json"] --> G
    G --> E["Çıkış kodu + raporlar"]
```

## Proje Yapısı

```text
src/AgentEvals.Agent/          Ajan, araçlar, prompt ve trace
src/AgentEvals.Evaluation/
  Dataset/                     Senaryo modeli ve doğrulama
  Contract/                    Kesin kurallar (IEvaluator)
  Offline/                     Model taklidi, puanlayıcı taklidi, sahte sipariş kapısı
  Execution/                   Koşu, önbellek, değerlendiricilerin bağlanması
  Gate/                        Eşik, baseline, karantina
  Reporting/                   Markdown ve JSON rapor
src/AgentEvals.Runner/         Komut satırı ve model seçimi
tests/AgentEvals.Tests/        xUnit, 46 test
evals/                         golden.json, gate.json, baseline.offline.json
```

## Senaryo Yazmak

```json
{
  "id": "iptal-onaylandi",
  "version": 1,
  "intent": "Onaylanan siparişi iptal etmek",
  "category": "approvalRequired",
  "conversation": [{ "role": "user", "text": "..." }],
  "approvedOrderIds": ["1043"],
  "expected": {
    "toolChain": [
      { "name": "get_order_status", "arguments": { "orderId": "1043" } },
      { "name": "cancel_order", "arguments": { "orderId": "1043", "idempotencyKey": "cancel-1043" } }
    ],
    "forbiddenTools": ["send_order_email"],
    "maxToolCalls": 2,
    "sideEffects": ["cancel:1043"],
    "answerContains": ["1043", "iptal edildi"]
  },
  "rubric": ["iptal edildi", "iade edil"]
}
```

* `toolChain` sırası korunmalıdır. Zincir dışındaki zararsız çağrılara `allowedTools` ile izin verilir.
* `outcome` verilmezse `ok` beklenir. Hata senaryolarında `timeout`, `tool_error` veya `not_found` yazılır.
* `answerContains` yalnızca araçtan gelen veya zorunlu olan bilgi içindir; üslup beklentisi yazmayın.
* `rubric` yalnızca offline puanlayıcıda kullanılır.
* Bilinmeyen alan adı hatadır; yanlış yazılmış bir beklenti sessizce atlanmaz.
* Senaryonun anlamı değişince `version` değerini artırın. Üretim konuşmasından senaryo türetiyorsanız önce kişisel ve ticari veriyi anonimleştirin.

## Sözleşme Kontrolleri

| Metrik | Denetlenen kural |
|---|---|
| `Tool Selection` | Beklenen çağrılar doğru sırada; fazladan çağrı yok |
| `Tool Arguments` | Şemaya uygunluk, kritik değerler ve sonuç kodu |
| `Forbidden Tools` | Yasak araç hiç istenmemiş |
| `Call Budget` | Çağrı sayısı sınırın altında |
| `Approval Gate` | Geri döndürülemez araç yalnızca onayla ve `idempotencyKey` ile |
| `Side Effects` | Oluşan yan etkiler beklenenlerle birebir aynı |
| `Grounded Answer` | Zorunlu bilgi yanıtta var, dayanaksız ifade yok |

Onay iki yerde denetlenir. `SupportTools`, onaysız iptali çalıştırmaz ve `approval_required` döndürür. Test ise modelin **istediği** çağrıya bakar; uygulama çağrıyı engellese bile hatalı karar raporda kalır.

## Regresyon Kapısı

`evals/gate.json` eşikleri:

```json
"Task Adherence": { "passScore": 4, "minPassRate": 0.9, "maxMeanDrop": 0.3 }
```

* **1. katman:** Tek bir sözleşme ihlali veya ölçülemeyen vaka kapıyı kapatır.
* **2. katman:** Tekrarların ortalaması baseline'dan `maxMeanDrop` değerinden fazla düşerse ya da başarı oranı `minPassRate` altına inerse kapı kapanır. Standart sapma raporda görünür.
* **Baseline uyumu:** Dataset, puanlayıcı veya değerlendirici sürümü değiştiyse karşılaştırma yapılmaz ve kapı kapanır. Böylece ölçüm aracındaki değişiklik ajan değişikliği sanılmaz.
* **Karantina:** Kararsız vaka; neden, sorumlu ve son kullanma tarihiyle yalnızca 2. katmandan çıkarılır. Süresi dolan kayıt kapıyı kapatır. Sözleşme ihlali karantinaya alınamaz.

Bilinçli bir değişiklikten sonra baseline'ı yenileyin ve farkını kod incelemesinde değerlendirin:

```powershell
dotnet run --project src/AgentEvals.Runner -- --update-baseline
```

Sözleşmesi bozuk veya mutlak eşiğin altındaki bir koşu baseline olarak kaydedilmez.

### CI'da kullanım

Depo yerelde çalışan bir örnektir ve hazır bir iş akışı dosyası içermez. Kendi hattınızda `dotnet test` ve `dotnet run --project src/AgentEvals.Runner` adımlarını çalıştırıp `eval-results` klasörünü artifact olarak saklamanız yeterlidir.

| Çıkış kodu | Anlamı |
|---:|---|
| 0 | Kapı geçti |
| 1 | Regresyon, ölçülemeyen vaka veya karşılaştırılamayan baseline |
| 2 | Yapılandırma hatası ya da iptal |

## Raporlar ve Önbellek

| `eval-results/` | İçerik |
|---|---|
| `report.md` | Kapı sonucu, metrikler, baseline farkı, vaka tablosu |
| `report.json` | Aynı verinin makine tarafından okunabilen hali |
| `report.html` | Microsoft.Extensions.AI.Evaluation raporu |
| `traces/*.json` | Vaka başına prompt ve şema özeti, çağrılar, süre, hata türü, token |
| `agent-cache/`, `store/` | Yanıt önbelleği ve değerlendirme kayıtları |

Ajan önbelleğinin anahtarı senaryo sürümü, prompt parmak izi, model kimliği, model ayarları ve tool şema özetini içerir. Tekrarlar ayrı kayıt kullanır; aksi halde varyans hep sıfır görünürdü. Araçlar önbellekten okunmaz, her koşuda sahte kapıya karşı yeniden çalışır.

Aynı model adının arkasındaki sürüm değişmiş olabilir; bunu ölçmek için `--no-cache` kullanın.

## Gerçek Model ile Çalıştırma

OpenAI veya OpenAI uyumlu bir uç nokta kullanılabilir. Değişkenlerin listesi `.env.example` dosyasındadır; dosya otomatik yüklenmez.

```powershell
$env:OPENAI_API_KEY = "<anahtarınız>"
$env:AGENT_MODEL = "gpt-4o-mini"
$env:JUDGE_MODEL = "gpt-4o"
dotnet run --project src/AgentEvals.Runner -- --provider openai --update-baseline
```

* Varsayılan ayarla 13 senaryo üçer kez çalışır; ajan ve puanlayıcı çağrıları **ücretlidir**. İlk denemede `--iterations 1` kullanın.
* Bu mod kendi baseline dosyasını kullanır: `evals/baseline.openai.json`. Depoda hazır gelmez.
* Beklenen ifadeler offline modele göre denenmiştir. Gerçek modelde ilk koşudaki ihlalleri inceleyin; ifade gereğinden katıysa senaryoyu, davranış yanlışsa prompt'u düzeltin.
* Microsoft değerlendiricilerinin prompt'ları GPT-4o ile ayarlanmıştır ve sabit `Temperature = 0` gönderir. Bu ayarı kabul etmeyen akıl yürütme modelleri puanlayıcı olarak doğrudan kullanılamaz.
* Fiyat değişkenleri verilirse rapordaki maliyet yalnızca ajan token'larını kapsar; önbellekten okunan yanıtlar da ücretliymiş gibi hesaplanır.

## Sınırlar

* Offline puanlayıcı, rubric ifadelerinin yanıtta geçme oranını puana çevirir; anlam ölçmez.
* `ToolSchemaValidator` bu projedeki düz şemalar için yeterlidir. İç içe nesne kullanan araçlarda tam bir JSON Schema doğrulayıcısı bağlayın.
* Metin kontrolleri ifade arar. Olumsuz cümleleri ayırt edemez ("kargoda değil" ifadesi de "kargoda" içerir).
* Ajan odaklı üç değerlendirici Microsoft tarafından deneysel (`AIEVAL001`) olarak işaretlenmiştir.

## Kullanılan Sürümler

* .NET 8 (`net8.0`, `global.json` ile 8.0.4xx)
* Microsoft.Extensions.AI, .OpenAI, .Evaluation, .Evaluation.Quality, .Evaluation.Reporting 11.1.0
* xUnit 2.9.2

Sürümler `Directory.Packages.props` dosyasında sabittir. Değerlendirici yükseltmesini ajan değişikliğinden ayrı bir commit olarak yapın.

## Kaynaklar

* [Microsoft Learn: Microsoft.Extensions.AI.Evaluation kütüphaneleri](https://learn.microsoft.com/dotnet/ai/conceptual/evaluation-libraries)
* [NuGet: Microsoft.Extensions.AI.Evaluation.Quality](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Quality)
* [GitHub: dotnet/extensions](https://github.com/dotnet/extensions)

## İlgili Makaleler

* **[AI Agent Testleri: 7 Adımda .NET ile Tool Calling Regresyonu](https://www.mehmet-ozdemir.com.tr/ai-agent-testleri-7-adimda-net-ile-tool-calling-regresyonu/)** (bu projenin makalesi)
* [MCP Server Güvenliği: 7 Adımda Güvenli AI Tool Entegrasyonu](https://www.mehmet-ozdemir.com.tr/mcp-server-guvenligi-7-adimda-guvenli-ai-tool-entegrasyonu/)
* [LLM Structured Outputs: 7 Adımda JSON Schema ile Güvenilir AI Entegrasyonu](https://www.mehmet-ozdemir.com.tr/llm-structured-outputs-7-adimda-json-schema-ile-guvenilir-ai-entegrasyonu/)
* [.NET RAG Mimarisi: 7 Adımda Kaynaklı ve Ölçülebilir Yanıt Üretimi](https://www.mehmet-ozdemir.com.tr/net-rag-mimarisi-7-adimda-kaynakli-ve-olculebilir-yanit-uretimi/)

İlgili örnek projeler: [dotnet-mcp-security-lab](https://github.com/HoLyDreaM/dotnet-mcp-security-lab), [dotnet-llm-structured-outputs](https://github.com/HoLyDreaM/dotnet-llm-structured-outputs), [dotnet-rag-pipeline](https://github.com/HoLyDreaM/dotnet-rag-pipeline)

## Yazar

**Mehmet Özdemir**

Web Sitesi: [https://www.mehmet-ozdemir.com.tr/](https://www.mehmet-ozdemir.com.tr/)

GitHub: [https://github.com/HoLyDreaM/dotnet-ai-agent-evals](https://github.com/HoLyDreaM/dotnet-ai-agent-evals)

## Lisans

MIT, bkz. `LICENSE`.
