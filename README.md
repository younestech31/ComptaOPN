# ComptaOPN — تسيير مكتب التوثيق

تطبيق مكتبي محلي لمساعدة مستخدم واحد في مكتب توثيق جزائري على تنظيم الملفات والحركات اليومية. الهدف الانتقال تدريجياً من أدوات مثل Excel إلى واجهة موحدة قابلة للتدقيق، لا إنشاء خدمة سحابية أو منتج تجاري متعدد المكاتب.

> **المستودع عام:** لا تُرفع بيانات الزبائن أو ملفات العقود أو كشوف الخزينة أو نسخ قواعد البيانات أو بيانات الدخول أو مفاتيح التشفير. استخدم بيانات اصطناعية فقط. لا تغيّر إعدادات الخصوصية أو الرخصة دون قرار صاحب المستودع.

## نقطة الانطلاق

- [حل .NET](ComptaOPN.sln) — WPF على .NET 10.
- [حالة التنفيذ](docs/implementation-status.md) — ما تم وما لم يتم وقيود النسخة الحالية.
- [نطاق التنفيذ العملي](docs/noyau-pratique.md) — نطاق MVP الداخلي.
- [قرار النطاق ADR-004](docs/decisions/ADR-004-proportionate-internal-scope.md) — إغلاق بوابات ما قبل التطوير وتحديد ما يؤجل.
- [سجل البوابات](docs/decisions/gate-register.md) — حالة كل بوابة وحدود قرار الإغلاق.
- [قرار SQLCipher ADR-005](docs/decisions/ADR-005-sqlcipher-dotnet-provider.md) — سبب تأجيل التخزين الدائم المشفر حتى اختيار المزود والترخيص.
- [المواصفات SRS](docs/srs/README.md) — سجل المتطلبات الأوسع، وليس كله ضمن أول دفعة.

## وثائق التصميم والمرجعيات

- [السياق والمرجعيات](docs/contexte.md)
- [قرار الحاسوب الواحد دون اتصال](docs/architecture/adr-003-single-pc-offline.md)
- [قرار الوحدات وCQRS](docs/architecture/adr-002-modular-clean-cqrs.md)
- [الخطة المعمارية](docs/architecture/plan-clean-architecture.md)
- [قرار العميل–الخادم السابق](docs/architecture/adr-001-local-client-server.md) — تاريخي، حل محله ADR-003.
- [إجراء النسخ والاستعادة](docs/operations/backup-restore-procedure.md)
- [خطة اختبارات القبول](tests/acceptance.md) — سيناريوهات أوسع، لا تعني أن جميعها نُفذت.

تظل المذكرات المحاسبية والبحثية مواد مراجعة؛ لا تُعامل كاعتماد قانوني أو جبائي أو كقواعد قابلة للتنفيذ تلقائياً.

## الحالة الحالية

الفرع feat/wpf-single-pc-foundation يحتوي أول نسخة من الحل ومشاريع Domain وApplication وInfrastructure وDesktop واختبارات أولية. الواجهة الحالية نموذج أولي يستخدم مستودعات **في الذاكرة فقط**. جميع السجلات الاصطناعية تضيع عند إغلاق التطبيق.

**ممنوع إدخال بيانات حقيقية في النسخة الحالية.** لم يُعتمد بعد مزود SQLCipher .NET وترخيصه وتوزيعه، ولم تُجر اختبارات تشفير أو نسخ أو استعادة فعلية. حارس SQLCipher موجود كبوابة فشل مغلق، لكنه لا يوفر المزود ولا التخزين بنفسه.

## التشغيل على Windows

يتطلب Windows و.NET 10 SDK. نفذ الأوامر التالية من جذر المستودع: dotnet restore ComptaOPN.sln، ثم dotnet build ComptaOPN.sln --configuration Release، ثم dotnet test ComptaOPN.sln --configuration Release، وبعدها dotnet run --project src/NotaryPro.Desktop/NotaryPro.Desktop.csproj.

يعرض التطبيق تحذيراً بأن البيانات مؤقتة. لا تستخدمه في عمل المكتب قبل إنجاز شروط الاستخدام الحقيقي الواردة في [حالة التنفيذ](docs/implementation-status.md).

## المعمارية

WPF / MVVM على حاسوب واحد، مع طبقات Domain وApplication وInfrastructure داخل عملية واحدة. لا يوجد خادم أو API أو LAN أو اتصال إنترنت إلزامي. مبالغ المجال بالدينار تتحول إلى سنتيمات صحيحة ضمن Int64؛ ولا تحدد النواة الحالية نسباً أو قواعد ضريبية أو تعريفة.
