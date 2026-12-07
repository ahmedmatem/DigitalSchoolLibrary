# EPUB v1

EPUB е файлов формат в съществуващия `ResourceType.Other = 9`, само за
`ResourceCollectionType.ELibrary = 2`. Няма нов enum, промяна на entity модела или
миграция. Не се изпълняват production миграции.

## Поток и достъп

1. Angular wizard избира „Друго“ за `.epub`; съществуващият upload-url API връща
   presigned PUT към частния R2 bucket с `application/epub+zip`.
2. Create/update прочита действителния R2 обект на сървъра и проверява съдържанието
   **преди** запис на ресурс/подаване за модерация. Името, клиентският MIME и
   декларираният размер не доказват валидността на EPUB. Невалиден upload не
   създава запис за модерация и не получава reader URL. Нереферирани отхвърлени
   uploads остават частни и подлежат на обичайната R2 lifecycle политика; не се
   изтриват автоматично ключове, които може да се използват от друг запис.
3. При create/update проверените байтове се записват под нов частен сървърен
   ключ `resources/validated/{guid}.epub`, за който никога не се издава клиентски
   PUT URL. Ресурсът сочи към това копие, не към upload ключа. Размерът се записва
   от действителните байтове. Подмяна на оригинала с все още валиден PUT URL не
   променя подаденото/одобреното съдържание. Проверка има допълнително и при
   одобряване/повторно подаване и преди всеки достъп.
4. `/api/resources/{id}/manage-epub`: само собственик Teacher или Admin, неархивиран
   ресурс. `/api/resources/{id}/epub`: автентикиран читател, Approved, съществуващи
   правила за аудитория. Директните адреси също се проверяват на сървъра.
5. Съществуващите `/open` и `/manage-open` връщат `fileFormat: "epub"` и защитен
   application URL, а не R2 bearer URL. `GET .../epub` връща ограничен JSON с
   безопасни глави. Отговорът е `Cache-Control: no-store`. Частният bucket и
   глобалният CORS остават непроменени.

## Граници и неподдържани книги

* Качен обект: до 50 MiB, независимо от декларирания размер.
* До 2048 ZIP записа; до 128 MiB общ разархивиран размер; до 8 MiB на запис.
* До 4 MiB XML документ, дълбочина 64 и 100 000 XML nodes; до 256 spine глави.
* До 16 MiB бюджет за генерираното съдържание, включително повторени embedded
  изображения. Размерите и броят записи се проверяват в central directory още
  преди `ZipArchive` да алокира записите. При четене също се проверяват байтовете.
* Една EPUB проверка на процес едновременно, включително bounded read от R2.
* Пътища с traversal, абсолютни адреси, дублирани/нееднозначни ZIP имена и symlink
  записи се отхвърлят. Архивът никога не се извлича върху файловата система.
* Поддържат се EPUB 2.0/3.0 с XHTML spine и reflowable оформление, без DRM.
  Encryption/rights, fixed layout, ZIP64/multi-volume, прекомерни/повредени архиви
  дават контролирана грешка на български.
* DTD се игнорира, XML resolver е изключен, entities не се резолват. Обичайните
  XHTML DOCTYPE декларации не изискват външни заявки.

## Изолиран четец

Няма нова runtime зависимост. Вместо `epub.js` (client-side ZIP, HTML/CSS processing
и ресурсни URL адреси), v1 използва native sandbox iframe и bounded сървърен EPUB
parser. Това покрива четене по глави, съдържание и размер на текста с по-малка
повърхност за активно съдържание. Angular `@defer` отделя EPUB четеца в lazy chunk.

Сървърът пресъздава whitelist от семантични XHTML елементи. Отстранява scripts,
формуляри, author CSS, iframe/object, SVG/MathML и всички активни атрибути/връзки.
Вградени PNG/JPEG/GIF/WebP изображения се приемат само от manifest, с проверен
raster signature, и се превръщат в bounded data URI. Външни изображения не се
изтеглят. Първата версия използва унифицирана четима типография; не запазва
оригиналното издателско оформление, вътрешни hyperlinks/бележки под линия,
SVG/MathML и мултимедия.

Оригинален HTML не се вмъква в Angular DOM. Изгледът използва `sandbox=""`
(без scripts и same-origin), CSP `default-src 'none'`, `script-src 'none'`,
`connect-src 'none'`, само data изображения и собствен inline CSS. Няма външни
fonts или мрежови ресурси. Съдържанието е в отделен opaque origin. При напускане
се отменят HTTP subscriptions и Angular премахва iframe; няма blob URL, workers
или глобални listener-и за освобождаване.

## Локална проверка

Тестовете в `SchoolLibrary.Infrastructure.Tests/Epub/` генерират книга на кирилица
с две глави и embedded PNG. `Fixtures/cyrillic.epub` е готов файл за ръчно качване.

```bash
dotnet restore
dotnet build --no-restore
dotnet test --no-build
# По избор генерира и DTO/EPUB artifacts за browser проверка:
EPUB_ARTIFACT_DIR=/tmp/epub-check dotnet test --no-build --filter FullyQualifiedName~Epub
```

HTTP тестът в `SchoolLibrary.Api.Tests/Controllers/EpubControllerTests.cs` използва
реални Identity cookies и InMemory DB със storage double. Проверява create,
модераторски достъп, одобрение, директни URL, 401/403/404 и последваща подмяна на
обекта. Не контактува с production SQL/R2.

За ръчна проверка: Teacher → Добави ресурс → Е-библиотека → избери файла → изпрати;
Admin → Модерация → Чети онлайн → одобри; Student → детайли → Чети онлайн.
Провери главите, размера на текста, сгънатото съдържание и ширина 390 px.
Реалният R2 upload и PostgreSQL поток остават отделна staging проверка.

## Променени файлове

* `SchoolLibrary.Api.Tests/Controllers/EpubControllerTests.cs`
* `SchoolLibrary.Api.Tests/SchoolLibrary.Api.Tests.csproj`
* `SchoolLibrary.Api/Controllers/ResourcesController.cs`
* `SchoolLibrary.Application/DTOs/ResourceDTOs/EpubBookDto.cs`
* `SchoolLibrary.Application/DTOs/ResourceDTOs/PublicResourceDetailsDto.cs`
* `SchoolLibrary.Application/DTOs/ResourceDTOs/ResourceDetailsDto.cs`
* `SchoolLibrary.Application/DTOs/ResourceDTOs/ResourceOpenDto.cs`
* `SchoolLibrary.Application/Interfaces/IFileStorageService.cs`
* `SchoolLibrary.Application/Interfaces/IResourceService.cs`
* `SchoolLibrary.Infrastructure.Tests/Epub/EpubAccessTests.cs`
* `SchoolLibrary.Infrastructure.Tests/Epub/EpubFixture.cs`
* `SchoolLibrary.Infrastructure.Tests/Epub/EpubReaderTests.cs`
* `SchoolLibrary.Infrastructure.Tests/Epub/EpubStorageTests.cs`
* `SchoolLibrary.Infrastructure.Tests/Fixtures/cyrillic.epub`
* `SchoolLibrary.Infrastructure/Epub/EpubReader.cs`
* `SchoolLibrary.Infrastructure/Services/ResourceService.cs`
* `SchoolLibrary.Infrastructure/Storage/R2FileStorageService.cs`
* `docs/epub-support.md`

## Резултат от проверките

* Backend: restore/build успешни; 179 теста преминават (Application 39,
  Infrastructure 91, API 49). 10 съществуващи PostgreSQL теста са пропуснати,
  защото няма зададен `SCHOOLLIBRARY_TEST_POSTGRES` за изолирана тестова база.
* Frontend: 50 теста преминават, production build успешен; EPUB четецът е в
  отделен lazy chunk.
* Chromium: 1440/390 px; upload wizard с mock R2 PUT, preview/approve/read,
  съдържание, глави, font controls, клавиатура и embedded PNG; без хоризонтален
  скрол. Scripts и външни image/CSS заявки са блокирани.
* HTTP integration: реални Identity cookies + InMemory DB/storage double;
  директни URL и модерация; подмяна на първоначалния upload не променя частното
  проверено копие за четене. Подмяна на самото проверено копие с невалиден архив
  също се отхвърля при следващото четене.
* Остава реална staging проверка с R2 (включително server-side PutObject за
  провереното копие) и изолирана PostgreSQL база. Production база не е променяна.
* Няма нови npm/NuGet зависимости. Няма нови enum стойности или миграция.
* Двете хранилища са само в `ai`, без commit/push/merge.
