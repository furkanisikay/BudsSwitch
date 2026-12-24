# BudsSwitch

Galaxy Buds kulaklığın Samsung olmayan bir Windows bilgisayarla telefon arasında kendiliğinden geçmesini sağlar;
pili, durumu ve kulaklığın kendi ayarlarını görev çubuğuna getirir.

[English](README.md)

<p align="center">
  <img src="docs/images/settings-noise-dark.png" width="760" alt="Ayar penceresi: solda kulaklıklar ve pil seviyeleri, sağda gürültü denetimi modları ve ayarları">
</p>

## Neden

Samsung, Otomatik geçişi yalnız kendi telefon, tablet ve bilgisayarlarında açıyor. Kulaklık, bağlanan her cihaz
için bir işaret tutuyor; işaret yoksa ikinci cihaz bağlanınca ilkini düşürüyor. BudsSwitch bu işareti kulaklık
her bağlandığında bilgisayar adına yazar; ses, elle yeniden bağlanmaya gerek kalmadan telefonla bilgisayar
arasında geçer.

Proje bu tek mesajla başladı. Bilgisayar kulaklığın tanıdığı bir cihaz olunca pili görmek ve gürültü denetimini
oradan değiştirmek de gerekti; küçük bir tepsi uygulamasına böyle dönüştü.

## Ne yapar

- **Otomatik geçiş.** Bağlantı işareti bildirmediğinde onu yeniden yazar (kulaklığın işareti kapanınca yitirdiği
  söyleniyor).
- **Kulaklık ortaya çıkınca "Bağlan" kartı.** Kulaklığı, bağlanmadığı bir bilgisayarın yanında kutudan çıkar:
  Samsung telefondaki pencere gibi, iki kulaklığı ve tek bir düğmesi olan bir kart çıkar. Düğme kulaklığı bağlar;
  kart sonra pil seviyelerini gösteren karta dönüşür.
- **Kulaklığı bu bilgisayara alma.** Kulaklık başka bir bilgisayardayken panonun ilk satırı Windows'tan onu buraya
  bağlamasını ister. Kulaklık birkaç saniyede gelir; kulaklık izin veriyorsa öbür bilgisayar da bağlı kalır
  ([Bilinen sınırlar](#bilinen-sınırlar)).
- **Araya girmeyen bildirimler.** Kulaklık bağlanınca bir kart, ses bu bilgisayara geçince bir şerit, bir
  kulaklığın pili %15'in altına inince bir uyarı. Klavye odağını almazlar, tam ekran uygulamanın üstüne çıkmazlar
  ve ekran görüntüsünün dışında tutulurlar.
- **Tepsi panosu.** Her kulaklığın ve kutunun pili, neyin şarj olduğu, her kulaklığın nerede olduğu (takılı,
  takılı değil, kutuda), sesin hangi cihazda olduğu ve gürültü denetimi.
- **Kulaklık ayarları.** Gürültü denetimi, ortam sesi, ekolayzer, ses dengesi, dokunma denetimleri, arama
  seçenekleri, kulaklığımı bul ve kulağa oturma testi kendi penceresinde. Seçtiğin değer hemen görünür ve yanında
  küçük bir halka döner; kulaklık onaylayınca halka onay işaretine dönüşür, üç saniye içinde yanıt gelmezse değer
  eskisine döner.
- **Geçmiş.** Bağlanmalar, kopmalar ve ses geçişleri gün gün; uygulamanın kendi günlüğünden okunur.
- **Küçük.** Yaklaşık 4 MB'lık tek bir dosya; kurulacak çalışma zamanı ya da arayüz çatısı yok, tek paket
  Microsoft'un Windows Runtime bağlayıcıları. Hiçbir şeyi belirli aralıklarla yoklamaz: bir Bluetooth cihazı
  bağlanınca ya da kopunca, kulaklık uzaktayken de yayınını duyunca Windows uygulamayı uyandırır.
- **Türkçe ve İngilizce.**

<p align="center">
  <img src="docs/images/panel-dark.png" width="300" alt="İki kulaklık kutuda şarj olurken tepsi panosu">
  &nbsp;&nbsp;
  <img src="docs/images/card-connected-dark.gif" width="300" alt="Kulaklık bağlanınca çıkan kart: kulaklıklar yerine oturur, pil düzeyleri dolar">
  &nbsp;&nbsp;
  <img src="docs/images/card-nearby-dark.gif" width="300" alt="Yakında ortaya çıkan kulaklığı bağlamayı öneren kart">
</p>

<p align="center">
  <img src="docs/images/card-switched-dark.gif" width="300" alt="Sesin bu bilgisayara geçtiğini söyleyen şerit">
</p>

## Durum

Kişisel bir proje; yalnız tek bir düzende kullanıldı ve ölçüldü:

| | |
|---|---|
| Kulaklık | Galaxy Buds2 Pro |
| Telefon | Galaxy S24 FE |
| Bilgisayar | Windows 11'li iki bilgisayar; çoğu, Realtek RTL8852AE Bluetooth kartı olanında |

Başka hiçbir şeyle denenmedi. Uygulama kulaklığı eşleşmiş adındaki "Buds" sözcüğünden tanır; başka modelleri de
görür, ama ayarlar yalnız durum mesajı Buds2 Pro düzenindeyse sunulur. Başka modellerden gelen bildirimlere
açığım.

Her şey gerçek kulaklıkta doğrulanmadı. Hangi mesajın kulaklıkta değiştirilip geri geldiğinin görüldüğü, hangisinin
yalnız sınamalarda koştuğu [docs/PROTOCOL.md](docs/PROTOCOL.md) dosyasında tek tek yazıyor (İngilizce).

## Kurulum

1. Kulaklığı Windows'un Bluetooth ayarlarından bilgisayarla eşleştir. Uygulama Windows 10 sürüm 2004 ve sonrası
   için derlenir; yalnız Windows 11'de çalıştırıldı.
2. Telefonda kulaklık ayarlarındaki **Otomatik geçiş** ve **Kesintisiz kulaklık bağlantısı** açık olsun.
3. `BudsSwitch.exe` dosyasını [son sürümden](https://github.com/furkanisikay/BudsSwitch/releases/latest) indir,
   kalıcı bir klasöre koy ve çalıştır. Tek dosyadır, .NET kurulumu istemez. İlk açılışta Windows ile başlamak
   isteyip istemediğini sorar.
4. Samsung'un Windows için "Galaxy Buds" uygulaması çalışıyorsa kapat: ayarların gittiği kanalı o tutar. Otomatik
   geçiş ve bildirimler iki durumda da çalışır; kanal yoksa pano gürültü modunu yalnız gösterir, ayarlar, kutu
   pili ve şarj işareti çıkmaz.

Dosya kod imzalı değil; bu yüzden Windows ilk çalıştırmada uyarabilir ("Windows kişisel bilgisayarınızı korudu"):
**Ek bilgi**'ye, sonra **Yine de çalıştır**'a bas. Her sürüm GitHub'da, bu depodaki kaynaktan derlenir; çalıştırmadan
önce [GitHub CLI](https://cli.github.com) ile bunu doğrulayabilirsin:

```powershell
gh attestation verify BudsSwitch.exe --repo furkanisikay/BudsSwitch
```

Kaldırmak için: panoda "Windows ile başlat"ı kapat ve Çıkış'ı seç; sonra dosyayı, `%LOCALAPPDATA%\BudsSwitch`
klasörünü ve `HKCU\Software\BudsSwitch` kayıt anahtarını sil.

## Kullanım

| Ne zaman | Ne görürsün |
|---|---|
| Kulaklık bilgisayara bağlandı | Ekranın altında bir kart: ad, iki kulaklık, pil seviyeleri |
| Kulaklık, bağlanmadığı bir bilgisayarın yanında kutudan çıktı | Aynı kart; seviyelerin yerinde **Bağlan** düğmesi. Yaklaşık 15 saniye sonra kendiliğinden gider |
| Ses telefondan bilgisayara geçti | Aynı yerde kısa bir şerit |
| Bir kulaklığın pili %15'in altına indi | Aynı şerit, kırmızı; bağlantı başına bir kez |
| Tepsi simgesine tıkladın | Pano: piller, kutu, şarj, kulaklıkların yeri, gürültü denetimi; ayarları ve geçmişi açan satırlar |
| Kulaklık başka bir cihazdayken tepsi simgesine tıkladın | Aynı pano; ilk satırı "Kulaklığı bu bilgisayara al" |
| Tepsi simgesine klavyeyle geldin | Aynı seçenekler Windows'un kendi menüsüyle; bütün kulaklık ayarları alt menülerde |

Tepsi simgesi kulaklık yokken soluk bir çerçeve, bağlıyken ve ses başka cihazdayken çerçeve, ses bu
bilgisayardayken doludur; bir kulaklığın pili %15'in altındaysa kırmızı, bir şey şarj oluyorsa yeşil nokta alır.

Ayar penceresinde Tab ve ok tuşları denetimler arasında gezer, Enter ya da boşluk basar, Esc kapatır.

## Kulaklığa ne gönderir

Otomatik geçiş kanalında iki mesaj: biri işareti yazar, öbürü kulaklıktan o anki değerlerini ister ve hiçbir şeyi
değiştirmez.

```
FC 0B 00 01 43 04 03 04 00 00 0B 02 1E AF CC
FC 06 00 01 44 00 02 9B 97 CC
```

Yanında bağlı bir cihaz hesap değerini gösterdikten sonra, iki bilgisayarın birlikte bağlı kalabilmesi için iki
mesaj daha: ilk mesajın o değeri de taşıyan uzun biçimi ve ayar kanalında tek baytı `02` olan 113 numaralı mesaj
("bu cihaz telefon sınıfında"); bu mesaj yalnız bu bilgisayar bağlı tek cihazken gönderilir. Nedenleri
[docs/PROTOCOL.md](docs/PROTOCOL.md) belgesinde.

"Kulaklığı bu bilgisayara al" satırı ve "Bağlan" kartı kulaklığa uygulamadan hiçbir şey göndermez: Windows'un
kendi Bluetooth ses sürücülerinden, Microsoft'un belgelediği bir istekle bağlanmalarını ister. Kartı ne zaman
göstereceğini bilmek için uygulama yalnız dinler: yayına yanıt vermez, yayının sunduğu ek veriyi de istemez.

Ayar kanalında yalnız tıkladığın ayar, arama sesi ve oturma testi; her biri kulaklığın okuduğu uzunlukta. Gerisi
kodda reddedilir (`SettingsChannel.MaySend`). Uygulama fabrika ayarına döndürme, yeniden başlatma, eşleştirme
modu, yazılım güncelleme ve hata ayıklama komutlarını hiçbir zaman göndermez; arama sesini yalnız iki kulaklık da
kulakta olmadığını bildirmişse başlatır.

Windows programı AirPods'a hiçbir şey göndermez. Linux programı AirPods'un kendi kanalında dört mesaj gönderir,
başka her mesajı kodda reddeder (`Aap.MaySend`): selamlama, bilgisayarın neler yapabildiği, değişikliklerin
bildirilmesi isteği ve tıkladığın dinleme modu. [AirPods](#airpods) bölümüne bak.

## Gizlilik

Uygulamada ağ kodu yok; yalnız Windows'la ve Bluetooth üzerinden kulaklıkla konuşur. Günlüğü bilgisayardaki bir
metin dosyasıdır: `%LOCALAPPDATA%\BudsSwitch\budsswitch.log`, 1 MB'ı geçince eski yarısı silinir. İçinde bağlantı
saatleri, kulaklığın Windows'taki adı, pil seviyeleri, kulaklığın durum mesajları ve bu bilgisayarın ve Windows'un
bağlantısını bildirdiği her cihazın Bluetooth adresinin son iki baytı vardır. Kulaklığın otomatik geçiş kanalında
gönderdiği iki bayttan uzun değerlerin (ad, adres, seri numarası) yalnız uzunluğu yazılır. Günlüğü bir kayda
eklemeden önce gözden geçir.

Günlüğün yanında iki küçük dosya durur: `account` ve `owner-id`; her biri kulaklığın, yanında bağlı bir telefon
için gösterdiği iki baytlık bir sayıdır (Bilinen sınırlar'a bak). Eşleşmiş kulaklık bağlı değilken uygulama
Windows'a Galaxy Buds'ın yaydığı yayını dinletir. Yakındaki başkalarının kulaklıkları da aynı türden yayın yapar;
uygulama her yayının iki baytını `owner-id` ile karşılaştırır ve kendi kulaklığınınki de içinde olmak üzere hiçbir
yayından bir şey saklamaz, günlüğe de yazmaz.

AirPods için uygulama, eşleşmiş cihazlardan hangilerinin üreticisinin Apple olduğunu kayıt defterinden okur. Bu
iş sırasında havaya hiçbir şey çıkmaz. Yalnız Apple'ın kulaklıkları sayılır, telefonları ve bilgisayarları
sayılmaz. Böyle bir kulaklık eşleşmiş ama bağlı değilken uygulama, Galaxy Buds için yaptığı gibi, Windows'a o
modelin yaptığı yayını sürekli dinletir. Kulaklık bağlıyken iki dakikada bir ve pano açıldığında, en çok yirmi
saniye dinletir. Yakındaki herkesin AirPods'u bu yayını yapar. Uygulama her yayının
modeline ve sinyal gücüne bakar, seninki saydığının pil düzeylerini bir sonraki yayına kadar tutar ve düzeyler
değiştiğinde günlüğe yazar. Yayının şifreli kısmını okumaz. Başka bir çiftten hiçbir şey saklamaz ve günlüğe
yazmaz. "AirPods takılınca bağla" seçeneğinin açık olup olmadığı günlüğün yanındaki üçüncü küçük dosyada,
`pods-auto` içinde durur. Bu seçenek açıkken uygulama, bir medya oturumu çalmaya başladığında ya da durduğunda
Windows'tan haber alır. Bir şeyin çaldığını öğrenir, ne çaldığını öğrenmez.

Linux'ta uygulama Apple'ın kulaklıklarını, sistemin Bluetooth hizmetinin eşleşmiş her cihaz için tuttuğu üretici
ve ürün numarasından tanır. Kulaklık bağlıyken onun kendi kanalını açık tutar. Pil düzeylerini, her kulaklığın
nerede olduğunu ve dinleme modunu günlüğe yazar. Kulaklığın başka her mesajının yalnız türü ve uzunluğu yazılır.
Seri numaralarını taşıyan mesaj ve öteki cihazlarının adreslerini taşıyan mesajlar da bunlara dahildir.
Eşleşmiş AirPods bağlı değilken uygulama, sisteme kısa aralıklarla Bluetooth cihazı aratır ve Apple cihazlarının
yayınını Windows'taki gibi okur. Sistem ararken yakındaki cihazların kendi listesi de dolar. "AirPods takılınca
bağla" açıkken masaüstündeki medya oynatıcıları, biri çalmaya başladığında ya da durduğunda uygulamaya haber
verir. Uygulama bir şeyin çaldığını öğrenir, ne çaldığını öğrenmez.

## Kod imzalama politikası (Code signing policy)

macOS uygulaması 1.2.0'dan itibaren imzalı ve Apple'ın noter onayından geçmiş olarak yayınlanır. Uygulama ve
disk görüntüsü bakımcının Developer ID sertifikasını taşır: `Developer ID Application: FURKAN ISIKAY (5486BAC22V)`.
Apple'ın noter onayı disk görüntüsüne iliştirilmiştir. Sertifikayı `codesign --display --verbose=2 BudsSwitch.app`
gösterir. `spctl --assess --type open --context context:primary-signature --verbose=2 BudsSwitch-macos.dmg` komutu
GitHub'ın makinesinde "accepted, source=Notarized Developer ID" yanıtını verdi. İndirilmiş bir kopyayı Mac'te
açan olmadı.

Windows programı henüz kod imzalı değil. Proje 15 Aralık 2026'da [SignPath Foundation](https://signpath.org)'ın
açık kaynak projelere yönelik programına başvurdu, yanıt gelmedi. Başvuru kabul edilirse Windows programı sonraki
sürümden başlayarak imzalanacak: ücretsiz kod imzalamayı [SignPath.io](https://signpath.io) sağlar, sertifika
SignPath Foundation'ındır. Hangi sürümlerin imzalı olduğu bu bölümde yazacak. Linux dosyaları imzalanmaz. Bir
sürümün her dosyası gibi onlar da `SHA256SUMS.txt` içinde listelenir ve derleme kanıtı taşır.

- **Kod yazan, inceleyen ve onaylayan:** bu deponun sahibi ve tek bakımcısı
  [furkanisikay](https://github.com/furkanisikay). Başkalarının değişiklikleri çekme isteğiyle gelir ve
  birleştirilmeden önce incelenir. Her imzalama isteğini de aynı kişi onaylar.
- **Dosyalar nereden gelir:** her sürümü GitHub Actions bu depodaki kaynaktan derler
  ([ci.yml](.github/workflows/ci.yml)). Hiçbir sürüm bir geliştiricinin bilgisayarında derlenmez ve her dosyanın
  derleme kanıtı vardır.
- **Gizlilik:** bu program, kullanıcı ya da programı kuran ve işleten kişi özellikle istemedikçe başka ağ
  sistemlerine hiçbir bilgi aktarmaz. Programda ağ kodu yok, bilgisayarda ne tuttuğu [Gizlilik](#gizlilik)
  bölümünde yazıyor.

## Bilinen sınırlar

- Kulaklık yalnız adından tanınır. Windows'ta adı değiştirilip içinden "Buds" çıkarılırsa bulunmaz.
- Telefon menzilden çıkıp geri gelince kulaklığa kendiliğinden bağlanmayabilir.
- İki bilgisayar ancak uygulama yanında bağlı bir telefon (ya da telefonu görmüş başka bir bilgisayar) gördükten
  sonra birlikte bağlı kalır ve ses aralarında geçer: kulaklık "bilgisayar" sınıfındaki iki cihazdan birini
  bırakır; uygulama bu yüzden kulaklığa bu bilgisayarın "telefon" sınıfında olduğunu söyler, bu da yalnız öyle bir
  cihazın taşıdığı hesap değeriyle geçerlidir. Uygulama bu iki baytlık değeri günlüğünün yanındaki `account`
  dosyasında saklar. 12-11'de iki bilgisayarla ölçüldü: ikisi de bağlıyken ses iki buçuk saat boyunca aralarında
  geçti; denendiği bir dakika boyunca telefon da bunlardan birinin yanında bağlı kaldı. Değer yokken ikinci
  bilgisayar yine birincinin yerini alır. Kulaklığın ikiden çok bağlantı tuttuğu hiç görülmedi; bu yüzden telefon
  ve iki bilgisayar birlikte bağlı kalamaz. Bir bilgisayar öbürünün ne yaptığını göremez.
- Kulaklık kutudan çıkınca, denendiği üç seferde de iki bilgisayardan yalnız birine döndü. Öbüründe "Bağlan" kartı
  çıkar ya da panosunda "Kulaklığı bu bilgisayara al" satırı durur.
- "Bağlan" kartı Samsung hesabına kayıtlı kulaklık ister; bir bilgisayar kulaklığın kimin olduğunu telefonun
  yanında ilk bağlandığında öğrenir ve o zamana kadar kart göstermez. Kart, kulaklığın kendisi bağlantıya davet
  ettiğinde çıkar: kutudan çıktıktan sonra yaklaşık bir dakika boyunca ve (bir kez görüldü) yanında bağlı bir
  cihaz ayrıldığında. Kulaklığın az önce ayrıldığı bilgisayar, kutu 20 saniyeden kısa kapalı kaldıysa kart
  göstermez. Düğmeye yalnız telefonun Bluetooth'u kapalıyken basıldı: telefon ve başka bir bilgisayar bağlıyken
  düğme üçüncü bir cihaz ekler ve kulaklığın o zaman hangisini bıraktığı ölçülmedi. Kulaklık yanıt vermediğinde
  kartın gösterdiği yalnız resimde görüldü. Dinleme Bluetooth kartının radyo zamanını paylaşır; aynı yongadaki Wi-Fi'a maliyeti ölçülmedi ve
  kartı kapatan bir ayar henüz yok.
- Kulaklık kapalıyken ya da menzil dışındayken satırın gösterdiği ("Yanıt yok, yeniden dene", 15 saniye sonra)
  gerçek kulaklıkta denenmedi.
- Bluetooth kartı bir kopmayı Windows'a bildirmezse uygulama da fark edemez: kulaklığa yoklama paketi göndermez.
  Bir kez görüldü; Bluetooth'u kapatıp açmak düzeltti.
- Ayarlar gönderildi ve onaylandı, ama her birinin kulakta nasıl duyulduğu denetlenmedi.
- Ayar kanalı açıkken sesin telefona geçişi, aramalar ve toplantılar ölçülmedi.
- Pencereleri uygulama kendisi çizer; ekran okuyucu içeriklerini okuyamaz. Her seçenek tepsi simgesinin klavye
  menüsünde de vardır ve o menü Windows'un kendi menüsüdür. Ekran Okuyucusu'yla denenmedi.
- Kaydırıcılar tıklanır ya da ok tuşlarıyla adım adım gider; tutup sürüklenmez.
- Yüksek karşıtlık temalarının renkleri çizilen resimlerde denetlendi, tema açıkken ekranda denenmedi.
- Kulaklığı yeniden adlandırma, oyun modu, 360 ses ve baş takibi yok.

## AirPods

**Deneysel, gerçek AirPods ile hiç denenmedi:** elimizde AirPods yoktu. Bu bölüm başkalarının bulup
yayınladıklarına bakılarak yazıldı. Windows ve Linux AirPods'a farklı yoldan ulaşır, bu yüzden bölüm iki
parçadır.

### Windows'ta

Bilgisayarla eşleşmiş AirPods ya da Beats bağlandığında BudsSwitch bağlandı kartını gösterir. Panoda iki
kulaklığın ve kutunun pil düzeyi, hangisinin şarj olduğu ve kulaklığın takılı olup olmadığı görünür. Program
kulaklığa hiçbir şey göndermez. Sayılar, AirPods'un yakındaki Apple cihazları için yaptığı kısa yayından okunur.
Bunun sonuçları:

- **Pil düzeyi %10 adımlarla gelir.** Kutunun düzeyi her yayında bulunmaz.
- **Başkasının AirPods'unu gösterebilir.** Yayın kulaklığın kime ait olduğunu söylemez. BudsSwitch yalnız senin
  kulaklığın bağlıyken, birkaç saniyelik aralıklarla dinler ve aynı modelden en güçlü duyduğu çifte inanır.
  Bilgisayara seninkinden yakın duran aynı model bir çift seninki sanılır.
- **Gürültü denetimi ve ayarlar yok.** AirPods bunları Windows'un yalnız sürücülere açtığı bir Bluetooth
  kanalından alır. Windows'ta bunları sunan programlar, Windows'un test kipini isteyen bir sürücü kurar.
  BudsSwitch sürücü kurmaz. Modu kulaklığın sapından değiştirirsin.
- **Bağlantıyı kulaklık kurmaz, bilgisayar ister.** Galaxy Buds otomatik geçiş işaretini aldıktan sonra
  bilgisayara kendisi geçer. AirPods, kendi protokolüyle konuşan cihazlar arasında kendiliğinden geçer ve bu
  konuşma Windows'un yalnız sürücülere açtığı kanaldan yapılır. Apple hesabı gerekmez:
  [LibrePods](https://github.com/librepods-org/librepods), Apple'ın üretici numarasını gösteren root'lu bir
  Android telefondan buna katılıyor. Bir Windows programı katılamaz. Bu yüzden burada bilgisayar Windows'tan
  bağlanmasını ister ve bunun üç yolu vardır:
  - **Kart.** AirPods'un bilgisayarın yakınında kutusundan çıktığında ya da kulağa takıldığında, hiçbir şeye
    bağlı olmadığını söylüyorsa, Bağlan düğmeli bir kart çıkar.
  - **Kendiliğinden, sen açarsan.** Panodaki "AirPods takılınca bağla" sen açana kadar kapalıdır. Açıkken:
    - Bilgisayarın hemen yanında kulağa takılan ve hiçbir şeye bağlı olmadığını söyleyen AirPods kart
      çıkmadan bağlanır.
    - Bu bilgisayar medya çalarken, yakında kulakta olan ve başka yerde kullanılmayan AirPods istenir: medya
      başladığında, bir de telefon onu kısa süreliğine aldığında, en çok üç kez. "Medya", tarayıcıların ve
      oynatıcıların Windows'un medya denetimlerine bildirdiği şeydir. Bildirim sesi medya sayılmaz.
  - **Panodaki "Kulaklığı bu bilgisayara al"**, istediğin an.

  Başka cihazda müzik çaldığını ya da aramada olduğunu söyleyen AirPods hiçbir zaman istenmez. Bu bilgisayarda
  medya çalmıyorken, bir şeye bağlı olan AirPods'a dokunulmaz. Bilgisayardan az önce ayrılmış AirPods da
  kutusuna konup çıkarılana ya da bir süre sessiz kalana kadar geri istenmez. Bu sıra Apple'ın kendi
  cihazlarının uyduğu sıradır: arama medyadan, medya arka plan sesinden önce gelir.
  [NTPods](https://github.com/arctumn/ntpods) bunu gerçek AirPods üzerinde çıkardı ve iPhone'un bir bildirim
  için bile kulaklığı geri aldığını yazıyor. Burada bunların hiçbiri gerçek cihazla denenmedi: iPhone'daki
  AirPods istenince geliyor mu, ve Apple'ın olmayan bir bilgisayar ona bağlıyken bağlantısı için ne diyor.
- AirPods Max ve Beats bir çift AirPods olarak çizilir, tek pil düzeyi iki tarafta da gösterilir.

### Linux'ta

Linux'ta bir program, AirPods'un pil ve mod bilgisini verdiği kanala doğrudan bağlanabilir. Sürücü ya da yönetici
yetkisi gerekmez. Eşleşmiş AirPods bağlandığında Linux programı bu kanalı açar ve kulaklığın orada söylediklerini
gösterir:

- **Kesin pil düzeyleri.** İki kulaklığın ve kutunun düzeyi yüzde bir adımlarla, hangisinin şarj olduğuyla
  birlikte görünür.
- **Her kulaklığın yeri.** Takılı, takılı değil ya da kutuda.
- **Gürültü denetimi.** Panonun ilk satırı AirPods'un bulunduğu modu gösterir ve değiştirir: Kapalı, Şeffaf mod,
  Engelleme ve bu modu olan modellerde Uyarlanabilir (AirPods Pro 2 ve 3, gürültü engellemeli AirPods 4). Satır,
  AirPods modunu bildirdikten sonra görünür. Gürültü denetimi olmayan AirPods hiç bildirmez. Satır, AirPods yeni
  modu bildirdiğinde değişir. AirPods modu kabul etmezse satır değişmez.

Program dört mesaj gönderir, başka mesaj göndermez: selamlama, bilgisayarın neler yapabildiği, değişikliklerin
bildirilmesi isteği ve tıkladığın mod. Kanal açılmazsa ya da kapanırsa AirPods Windows'taki gibi yayınından
okunur: düzeyler %10 adımlarla görünür, gürültü satırı görünmez. Pano açıldığında kanal bir kez daha denenir, en
çok üç kez.

**Bağlanma** yukarıda Windows için yazılan kurallarla çalışır: kart, "AirPods takılınca bağla" ve bu
bilgisayarın medyası. İki fark var:

- **Dinlemenin bedeli daha yüksek.** Linux'ta bir programın yayını duyması için, kurulduğu hâliyle her sistemde
  çalışan tek yol sisteme Bluetooth cihazı aratmaktır. Bu etkin bir taramadır. Bu yüzden eşleşmiş AirPods bağlı
  değilken Linux programı her on beş saniyenin dört saniyesinde dinler ve ortaya çıkan kulaklığı en çok on bir
  saniye gecikmeyle fark eder. Kulaklığın kanalı açıkken hiç dinlemez.
- **"Medya", oynatıcıların masaüstüne bildirdiğidir** (MPRIS, medya tuşlarının arkasındaki arayüz). Oraya
  bildirmeyen bir tarayıcı ya da oynatıcı fark edilmez.

Linux'ta da olmayan:

- **Cihazların arasında kendiliğinden geçiş (iPhone ile Mac arasındaki gibi).** AirPods bunu yalnız Apple'ın
  üretici numarasını gösteren bir cihazla yapar. Linux'ta bu, sistemin Bluetooth ayar dosyasına eklenen bir
  satırdır ve bilgisayarın her cihaza söylediğini değiştirir. Bunu bulan
  [LibrePods](https://github.com/librepods-org/librepods), AirPods'un o zaman bağlantıyı kesebildiğini yazıyor.
  BudsSwitch o dosyaya dokunmaz ve AirPods'u başka bir cihazdan alan mesajları göndermez.

AirPods'un varsa dene ve bir [kayıt](https://github.com/furkanisikay/BudsSwitch/issues) aç: model, panonun
gösterdiği ve aynı anda iPhone'un gösterdiği. Yayının ve kanaldaki mesajların yapısı, her parçasının nereden
okunduğuyla birlikte [docs/PROTOCOL.md](docs/PROTOCOL.md) içinde. Mac'te AirPods'un bunlara ihtiyacı yok.
[LibrePods](https://github.com/librepods-org/librepods) Linux'ta ve Android'de AirPods ile çok daha fazlasını
yapıyor.

## Linux ve macOS

**Linux ve macOS programları deneyseldir.** [Linux'ta AirPods](#linuxta) dışında yukarıda anlatılan her şey Windows programı içindir ve gerçek
kulaklıkla kullanılmış tek program odur. İkisi de 1.2.0'dan itibaren her sürümde yer alır. macOS uygulaması
imzalıdır ve Apple'ın noter onayından geçmiştir. İkisini de gerçek kulaklıkla deneyen olmadı.

Linux'ta denemek için (64 bit Intel ya da AMD):

1. Kulaklığı sistemin Bluetooth ayarlarından eşleştir. Windows'ta olduğu gibi, telefonda kulaklık ayarlarındaki
   **Otomatik geçiş** ve **Kesintisiz kulaklık bağlantısı** açık olsun.
2. Ubuntu ya da Debian'da
   [BudsSwitch-linux-x64.deb](https://github.com/furkanisikay/BudsSwitch/releases/latest/download/BudsSwitch-linux-x64.deb)
   dosyasını indir, `sudo apt install ./BudsSwitch-linux-x64.deb` komutunu çalıştır ve BudsSwitch'i uygulamalar
   menüsünden başlat. Kaldırmak için `sudo apt remove budsswitch` yeter. Başka bir dağıtımda
   [BudsSwitch-linux-x64.tar.gz](https://github.com/furkanisikay/BudsSwitch/releases/latest/download/BudsSwitch-linux-x64.tar.gz)
   arşivini kendine ait bir klasöre aç ve `./BudsSwitch` dosyasını çalıştır. İkisi de Ubuntu 24.04'te derlenir
   ve en az o sistemdeki kadar yeni bir C kitaplığı ister. Paket bunu belirtir, apt daha eski sistemde kurmaz.
3. Çalışsın ya da çalışmasın, bir [kayıt](https://github.com/furkanisikay/BudsSwitch/issues) aç ve hangi
   kulaklık, hangi telefon, hangi Linux olduğunu yaz. Günlük `~/.local/share/BudsSwitch/budsswitch.log`
   dosyasıdır. Eklemeden önce [Gizlilik](#gizlilik) bölümünün dediği gibi içine bir bak.

Paketi GitHub'ın makinesi boş bir Ubuntu 24.04'e kurdu, orada başlattı ve kaldırdı. Başka bir dağıtıma ya da
sürüme kurulmadı.

Mac'te denemek için (Apple silicon ya da Intel):

1. Kulaklığı Sistem Ayarları, Bluetooth bölümünden eşleştir. Telefondaki aynı iki ayar açık olsun.
2. [Son sürümdeki](https://github.com/furkanisikay/BudsSwitch/releases/latest) `BudsSwitch-macos.dmg` dosyasını
   aç, BudsSwitch'i Applications klasörüne sürükle ve başlat. macOS bir kez BudsSwitch'in Bluetooth kullanıp
   kullanamayacağını sorar. Sen izin verene kadar uygulama Bluetooth'u olmayan bir Mac'teki gibi davranır.
   Simgesi menü çubuğundadır, Dock'ta görünmez.
3. Kaldırmak için "Oturum açılınca başlat"ı kapat, menüsünden çık, sonra uygulamayı ve
   `~/Library/Application Support/BudsSwitch` klasörünü sil.
4. Ne olduğunu bir [kayıt](https://github.com/furkanisikay/BudsSwitch/issues) açıp yaz. Günlük
   `~/Library/Application Support/BudsSwitch/budsswitch.log` dosyasıdır.

onurakbas'ın [BudsSwitchMac](https://github.com/onurakbas/BudsSwitchMac) çalışması bu programın macOS için
yeniden yazılmış halidir ve gerçek kulaklıkla çalıştı. Bunun çalıştığını bildiren biri çıkana kadar Mac'te
daha iyi seçenek odur.

Bugüne kadar ne, nerede çalıştırıldı:

| | Linux | macOS |
|---|---|---|
| Derlendi, kendi testlerinden geçti, her pencereyi çizdi | Bir Ubuntu 24.04'te (WSL içinde) ve GitHub'ın Ubuntu makinesinde | GitHub'ın macOS makinesinde |
| Pencereler açılıp kullanıldı (tıklama, tuş, zamanlayıcı) | Bellekte. Ekranda (WSLg ve GitHub makinesinde openbox'lı bir X sunucusu) yalnız açıldı | Bellekte. O makinenin masaüstünde yalnız açıldı |
| Normal başlatıldı, ardından ikinci kez başlatıldı | Yayınlanan program GitHub makinesinde Bluetooth olmadan açıldı, beş saniye sonra hâlâ çalışıyordu. İkinci başlatma yalnız WSL'de denendi | Uygulama GitHub makinesinde disk görüntüsünden çıkarılıp başlatıldı: Apple silicon yarısı ve Rosetta üzerinden Intel yarısı, ikisi de beş saniye sonra hâlâ çalışıyordu. Bakılan tek görüntüde simgesi menü çubuğundaydı, Dock'ta yoktu. İkinci başlatma denenmedi |
| Kulaklıkla konuşur | BlueZ için yazıldı, yalnız BlueZ'un ve kulaklığın taklidiyle çalıştırıldı | IOBluetooth için yazıldı. GitHub'ın makinesinde radyo yok: uygulama orada macOS'e sordu, izin aldı ve açık radyo olmadığı yanıtını aldı. Kitaplığın kendi denetimi geçti (sistemin teslim edeceği veri okuyana ulaşıyor). Finder'ın başlattığı gibi başlatıldığında macOS Bluetooth sorusunu ekrana getirdi ve yanıtlayan olmadığı sürece uygulama çalışmayı sürdürdü. İki sistemin ortak kodu, programın içinde oynatılan taklit kulaklıkla çalıştırıldı |
| Gerçek Galaxy Buds ile çalıştırıldı | Hiç | Hiç |

Taklitle yapılan denemede uygulama eşleşmiş kulaklığı buldu, bağlanmasını istedi, iki kanalı açtı, pil
düzeylerini okudu ve dört saniye sonra [Kulaklığa ne gönderir](#kulaklığa-ne-gönderir) bölümündeki iki iletiyi
baytı baytına yazdı. Bu deneme iki şeyi gösteremez: gerçek bir BlueZ'un gerçek kulaklığın kanallarını bulduğunu
ve gerçek kulaklığın işareti bir Linux bilgisayardan kabul ettiğini. macOS'te sistemin kendi Bluetooth'u için
bunların hiçbiri gösterilmedi: orada kanal açan hiçbir çağrı bugüne kadar bir cihaza karşı yapılmadı.

[portable](portable) klasörü Windows programındaki pencereleri, çizimi ve protokol kodunu olduğu gibi derler.
Windows'tan farkları:

- **Galaxy Buds için "Bağlan" kartı yok.** Program Galaxy Buds'ın yayınını dinlemez. "Kulaklığı bu bilgisayara
  al" satırı vardır ve sistemden kulaklığı bağlamasını ister. AirPods için Linux programı yayını dinler ve kartı
  gösterir, [Linux'ta AirPods](#linuxta) bölümüne bak.
- **Tepsi simgesi masaüstüne bağlı.** GNOME, AppIndicator eklentisi olmadan simge göstermez. macOS'te tıklama
  panoyu açmaz, bir menü açar. Program çalışırken onu yeniden başlatmak her yerde panoyu açar ve simgenin
  menüsünde "Panoyu aç" satırı vardır.
- **Kartlar ekran paylaşımında ve kayıtlarda görünür**, tam ekran uygulamaların üstünde de çıkar. Kartın
  açıldığı üç masaüstünden ikisinde (WSLg ve GitHub'ın macOS makinesi) kart klavye odağını aldı, Windows'ta ise
  hiç almaz. openbox altında almadı. Linux ekranında karta bakan henüz olmadı. Birleştiricisi olmayan X
  sunucusunda pencere saydamlık bildirmedi, yani kartın köşeleri orada saydam çıkmaz.
- Program çökerse onu yeniden başlatan bir şey yok ve sistemin "hareketi azalt" ayarı okunmuyor. Bilgisayar
  uykudan dönünce program kendiliğinden yeniden bakmaz, panoyu açmak baktırır.
- Arayüz yazı tipi [Inter](portable/fonts/Inter-LICENSE.txt), simgeler
  [Fluent System Icons](portable/fonts/FluentSystemIcons-LICENSE.txt) yazı tipinden gelir. Windows'un kendi
  yazı tipleri başka sistemde dağıtılamaz.
- Tek küçük dosya olmaz: Windows'un Windows programı için kendisinin yaptığı işleri orada Avalonia ve Skia
  yapar ve program onları yanında taşır. GitHub'ın makinelerinde yayınlandığında Linux için üç dosyada 28,9 MB
  tuttu. macOS için disk görüntüsü 20,9 MB tuttu ve içinde iki tür Mac için tek uygulama var.
- macOS uygulamasını yalnız bu deponun kendi iş akışı Developer ID sertifikasıyla imzalar ve noter onayına
  gönderir. Başka yerde (bir çatalda, çataldan gelen bir çekme isteğinde, kendi Mac'inde) derlenirse imzası
  geçicidir ve başka bir Mac, sahibi elle izin verene kadar onu açmaz. İmzalı uygulama, sıkılaştırılmış
  çalışma zamanı açıkken GitHub'ın makinesinde imzasız olanla aynı üç biçimde başlatıldı.
- macOS'te uygulamanın Dock'ta simgesi ve ekranın üstünde kendi menüsü yoktur. Her şeye menü çubuğundaki
  simgesinden ulaşılır.

Nerede ne durur: günlük, `account`, `owner-id` ve `language` dosyaları Linux'ta `~/.local/share/BudsSwitch`,
macOS'te `~/Library/Application Support/BudsSwitch` klasöründedir. "Oturum açılınca başlat" seçeneği
`~/.config/autostart/budsswitch.desktop` ya da `~/Library/LaunchAgents/budsswitch.plist` dosyasını yazar.

Üzerinde çalışmak için (macOS'te `clang` ve `zlib1g-dev` yerine Xcode komut satırı araçları gerekir):

```sh
dotnet run --project portable -c Debug -- --selftest
BUDSSWITCH_CHECK_DATA=/tmp/budsswitch-check dotnet run --project portable -c Debug -- --hostcheck /tmp/budsswitch-pictures
dotnet publish portable -c Release -r linux-x64 -o publish      # ya da osx-arm64, osx-x64
bash portable/packaging/make-mac.sh publish publish-x64 1.2.0 mac    # Mac'te: uygulama ve disk görüntüsü
```

`--hostcheck` gerçek pencereleri bellekte açar, bir kullanıcının yapacağı gibi kullanır ve gösterdiklerini resim
olarak kaydeder. `bluetooth` verilmedikçe Bluetooth'a dokunmaz, verildiğinde de yalnız kendi veri yolundaki
[taklide](portable/checks/fake-bluez.py) karşı çalışır.

## Derleme

.NET 10 SDK ve Visual Studio'nun "C++ ile masaüstü geliştirme" iş yükü gerekir (Native AOT bağlayıcıyı oradan alır).

```powershell
dotnet run -c Debug -- --selftest
dotnet publish -c Release -o publish
```

Bağlama adımı `vswhere.exe` hatası verirse önce `C:\Program Files (x86)\Microsoft Visual Studio\Installer`
klasörünü `PATH`'e ekle.

`--selftest`, çerçeve ayrıştırıcıları gerçek kulaklıktan yakalanmış mesajlarla, Windows yapılarının boyutlarını
başlık dosyalarındaki değerlerle, ayar modelini, her ayar sayfasının yerleşimini, hareket eğrilerini ve renklerin
karşıtlık oranlarını sınar.

`--render` arayüz üzerinde çalışırken işe yarar: bir kartın, panonun ya da bir ayar sayfasının resmini örnek bir
kulaklıkla kaydeder, gerçek kulaklığa hiçbir şey göndermez. Kartlar ekran görüntüsüne girmez; bu dosyadaki
resimler de böyle alındı. Hareketli olanlar, kartın ilk 1,3 saniyesinin her 33 milisaniyesi için alınmış birer
resmin ffmpeg ile birleştirilmiş halidir.

```powershell
dotnet run -c Debug -- --render settings dark english page 3 out.png
```

Bu iki kip yalnız Debug derlemesinde vardır. Yayınlanan programda (`publish\BudsSwitch.exe`) ikisi de yoktur.

### Sürümler

`main` dalına yapılan her gönderimde GitHub öz sınamayı koşar, programı derler ve bir kez başlatır
([ci.yml](.github/workflows/ci.yml)). Bunlar geçerse ve `BudsSwitch.csproj` içindeki `<Version>` henüz
yayınlanmamış bir sürümü gösteriyorsa aynı koşu sürümü yayınlar: Windows programı, Linux sınamaları geçtiyse
Linux paketleri ve `SHA256SUMS.txt`. Sürümün metni [CHANGELOG.md](CHANGELOG.md) dosyasında o sürümün bölümüdür.

## Nasıl çalışır

İki kanal, mesajlar, durum mesajının düzeni ve gerçek kulaklıkta ölçülenler [docs/PROTOCOL.md](docs/PROTOCOL.md)
dosyasında (İngilizce).

## Teşekkür

Otomatik geçiş işaretinin ne olduğu ve hangi mesajla yazıldığı
[GalaxyBudsClient #729](https://github.com/timschneeb/GalaxyBudsClient/pull/729) çalışmasından geliyor. Özellik
numaraları, ayar mesajları ve durum mesajının düzeni
[GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient)'in kaynağından okundu. Ondan kod alınmadı;
BudsSwitch, onun belgelediği protokole göre sıfırdan yazıldı.

Kulaklığın işareti ne kadar sakladığı ve hesap değerini de taşıyan mesajın düzeni
[galaxy-buds-multipoint](https://github.com/id6917824/galaxy-buds-multipoint) çalışmasından geliyor. Eşleşmiş bir
ses cihazını Windows'a bağlatmanın yolunu Microsoft
[KSPROPERTY_ONESHOT_RECONNECT](https://learn.microsoft.com/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect)
adıyla belgeliyor.

macOS'ta kanalı açan IOBluetooth çağrılarının sırası ve o çatının orada yanlış yaptığı iki şey, onurakbas'ın
[BudsSwitchMac](https://github.com/onurakbas/BudsSwitchMac) çalışmasından geliyor. O, bu programın menü çubuğu
uygulaması olarak yeniden yazılmış hali ve gerçek kulaklıkla çalıştı. Mac'in varsa bugün kullanılacak olan o.

AirPods'un ne yayınladığı ve nasıl okunduğu şu çalışmalardan geliyor:
[furiousMAC/continuity](https://github.com/furiousMAC/continuity), [CAPod](https://github.com/d4rken-org/capod),
[AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop), [OpenPods](https://github.com/adolfintel/OpenPods)
ve [LibrePods](https://github.com/librepods-org/librepods). Bunlar okundu, hiçbirinden kod alınmadı. Kendi
testlerimizdeki yayınlar, CAPod yazarlarının gerçek kulaklıklardan yakaladıklarıdır.

Samsung ve Galaxy Buds, Samsung Electronics'in markalarıdır. AirPods ve Beats, Apple Inc.'in markalarıdır. Bu
proje ikisiyle de bağlantılı değildir ve ikisi tarafından da desteklenmez. Galaxy Buds ile üreticisinin
desteklemediği yollarla konuşur; kullanım riski sana aittir.

## Lisans

Telif hakkı (C) 2026 Furkan IŞIKAY

BudsSwitch, [GNU Affero Genel Kamu Lisansı sürüm 3](LICENSE) ile sunulan özgür bir yazılımdır. Hiçbir garanti
verilmez.
