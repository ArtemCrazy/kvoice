# Сторонние компоненты

- [TinyASR](https://github.com/dkaraush/tinyasr/tree/39021c5372df3d311c9968583c60331e03ab097b), [карточка модели Telegram Messenger](https://huggingface.co/TelegramMessenger/TinyASR). GNU GPL 3.0 или более поздняя версия. Код, заголовки и README в `vendor/tinyasr` соответствуют ревизии `39021c5372df3d311c9968583c60331e03ab097b`. Оригинальная [модель en-ru-uk](https://raw.githubusercontent.com/dkaraush/tinyasr/39021c5372df3d311c9968583c60331e03ab097b/models/en-ru-uk.tzf.gz) распространяется без изменения. В документации разработчики указывают [YODAS v3](https://huggingface.co/datasets/espnet/yodas3) как основной набор данных. Сведения об авторах записей и атрибуция приведены в карточке набора.
- [Silero VAD](https://github.com/snakers4/silero-vad), Silero Team, [MIT](licenses/Silero-VAD.txt). [Файл детектора речи](https://raw.githubusercontent.com/dkaraush/tinyasr/39021c5372df3d311c9968583c60331e03ab097b/models/silero_vad.onnx.gz) взят из той же ревизии TinyASR.
- Стандартная библиотека [Rust](https://www.rust-lang.org/), The Rust Project Contributors, [MIT](licenses/Rust-MIT.txt).

Текст GNU GPL находится в [LICENSE](LICENSE). При публикации бинарных сборок приложите исходный код соответствующей версии, модели, инструкции сборки и тексты лицензий. Имена сторонних продуктов обозначают совместимость и происхождение компонентов.
