# Changelog

## 1.0.0 — 2026-12-26

* İlk sürüm: .NET 8 ile tool calling regresyon testi ve değerlendirme hattı
* Sipariş destek ajanı: dört araç, sürümlü prompt, uygulama tarafında onay denetimi, araç zaman aşımı ve trace kaydı
* 9 kategoride 13 senaryoluk golden dataset ve yükleme sırasında tutarlılık denetimi
* LLM kullanmayan `ToolContractEvaluator`: yedi sözleşme metriği
* `ToolCallAccuracyEvaluator`, `IntentResolutionEvaluator` ve `TaskAdherenceEvaluator` bağlantısı
* API anahtarı gerektirmeyen model ve puanlayıcı taklidi; dört kasıtlı regresyon davranışı
* İsteğe bağlı OpenAI uyumlu model desteği
* Sürüm bilgisi içeren yanıt önbelleği; Markdown, JSON, HTML rapor ve vaka başına trace
* İki katmanlı regresyon kapısı: baseline farkı, başarı oranı, standart sapma ve süreli karantina
* xUnit ile 46 test
