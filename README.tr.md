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
  <img src="docs/images/card-connected-dark.png" width="300" alt="Kulaklık bağlanınca çıkan kart">
  &nbsp;&nbsp;
  <img src="docs/images/card-nearby-dark.png" width="300" alt="Yakında ortaya çıkan kulaklığı bağlamayı öneren kart">
</p>

## Durum

Kişisel bir proje; yalnız tek bir düzende kullanıldı ve ölçüldü:

| | |
|---|---|
| Kulaklık | Galaxy Buds2 Pro |
| Telefon | Galaxy S24 FE |
| Bilgisayar | Windows 11'li iki bilgisayar; çoğu, Realtek RTL8852AE Bluetooth kartı olanında |

Başka hiçbir şeyle denenmedi. Uygulama Galaxy Buds adaylarını eşleşmiş addaki "Buds" sözcüğüyle bulur. Otomatik yazma için geçerli protokol yanıtı, ayarlar için tanınan durum mesajı gerekir. Diğer markaların eşleşmiş ses cihazları panelden seçilip Windows üzerinden bağlantı istenebilir. Windows bağlı cihaz için pil yüzdesi sağlıyorsa panel ve tepsi simgesi açıklaması bunu gösterir. Başka modellerden gelen bildirimlere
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

## Gizlilik

Uygulamada ağ kodu yok; yalnız Windows'la ve Bluetooth üzerinden kulaklıkla konuşur. Günlüğü bilgisayardaki bir
metin dosyasıdır: `%LOCALAPPDATA%\BudsSwitch\budsswitch.log`, 1 MB'ı geçince eski yarısı silinir. İçinde bağlantı
saatleri, kulaklığın Windows'taki adı, pil seviyeleri, kulaklığın durum mesajları ve bu bilgisayarın ve Windows'un
bağlantısını bildirdiği her cihazın Bluetooth adresinin son iki baytı vardır. Kulaklığın otomatik geçiş kanalında
gönderdiği iki bayttan uzun değerlerin (ad, adres, seri numarası) yalnız uzunluğu yazılır. Günlüğü bir kayda
eklemeden önce gözden geçir.

Günlüğün yanında her cihaza özel `account-<adres>` ve `owner-id-<adres>` dosyaları durur; her biri kulaklığın, yanında bağlı bir telefon
için gösterdiği iki baytlık bir sayıdır (Bilinen sınırlar'a bak). Eşleşmiş kulaklık bağlı değilken uygulama
Windows'a Galaxy Buds'ın yaydığı yayını dinletir. Yakındaki başkalarının kulaklıkları da aynı türden yayın yapar;
uygulama her yayının iki baytını `owner-id` ile karşılaştırır ve kendi kulaklığınınki de içinde olmak üzere hiçbir
yayından bir şey saklamaz, günlüğe de yazmaz.

## Bilinen sınırlar

- Samsung özellikleri için adda "Buds" bulunmalı, otomatik yazma için geçerli protokol yanıtı alınmalıdır; ad üretici kimliğini kanıtlamaz.
- Genel bağlantı listesi Bluetooth ses/video sınıfını ve Windows ses aygıtı adını kullanır; bazı cihazlar görünmeyebilir veya isteği kabul etmeyebilir. Aynı adlı cihazlar seçilemez.
- Eski `account` ve `owner-id` dosyaları kullanılmaz. Her kulaklık için değerleri öğrenmek üzere telefonu yanında yeniden bağlayın; eski günlükler ve dosyalar otomatik silinmez.
- Telefon menzilden çıkıp geri gelince kulaklığa kendiliğinden bağlanmayabilir.
- İki bilgisayar ancak uygulama yanında bağlı bir telefon (ya da telefonu görmüş başka bir bilgisayar) gördükten
  sonra birlikte bağlı kalır ve ses aralarında geçer: kulaklık "bilgisayar" sınıfındaki iki cihazdan birini
  bırakır; uygulama bu yüzden kulaklığa bu bilgisayarın "telefon" sınıfında olduğunu söyler, bu da yalnız öyle bir
  cihazın taşıdığı hesap değeriyle geçerlidir. Uygulama bu iki baytlık değeri günlüğünün yanındaki cihaza özel hesap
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
resimler de böyle alındı.

```powershell
dotnet run -c Debug -- --render settings dark english page 3 out.png
```

Bu iki kip yalnız Debug derlemesinde vardır. Yayınlanan programda (`publish\BudsSwitch.exe`) ikisi de yoktur.

### Sürümler

`main` dalına yapılan her gönderimde GitHub öz sınamayı koşar, programı derler ve bir kez başlatır
([ci.yml](.github/workflows/ci.yml)). Bunlar geçerse ve `BudsSwitch.csproj` içindeki `<Version>` henüz
yayınlanmamış bir sürümü gösteriyorsa aynı koşu sürümü çalıştırılabilir dosyayla birlikte yayınlar. Yani yeni
sürüm çıkarmak o tek sayıyı değiştirmektir.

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

Samsung ve Galaxy Buds, Samsung Electronics'in markalarıdır. Bu proje Samsung ile bağlantılı değildir ve Samsung
tarafından desteklenmez. Kulaklığınla, üreticisinin desteklemediği yollarla konuşur; kullanım riski sana aittir.

## Lisans

Telif hakkı (C) 2026 Furkan IŞIKAY

BudsSwitch, [GNU Affero Genel Kamu Lisansı sürüm 3](LICENSE) ile sunulan özgür bir yazılımdır. Hiçbir garanti
verilmez.
