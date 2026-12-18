// Опрос игроков Sky Arc: создаёт Google Форму с 15 вопросами в вашем Google Диске.
// Запуск: script.google.com → «Новый проект» → вставить этот код → выбрать функцию createSkyArcSurvey → «Выполнить»
// → разрешить доступ к Формам. Ссылки на форму (редактировать и пройти опрос) появятся в «Журнале выполнения».
function createSkyArcSurvey() {
  var form = FormApp.create('Sky Arc — опрос игроков');
  form.setDescription('Привет! Sky Arc — 2D-приключение в небесных землях: лобби, кристалл, забеги по этажам, 25 боссов, герои, питомцы и кооператив. ' +
    'Ответьте, пожалуйста, на несколько вопросов — это займёт 3–4 минуты и поможет сделать игру лучше. Опрос анонимный.');
  form.setProgressBar(true);
  form.setConfirmationMessage('Спасибо! Ваши ответы помогут сделать Sky Arc лучше.');

  form.addMultipleChoiceItem().setTitle('Сколько вам лет?')
    .setChoiceValues(['До 12', '12–15', '16–18', '19–25', '26 и старше']).setRequired(true);
  form.addMultipleChoiceItem().setTitle('Как часто вы играете в игры на телефоне или компьютере?')
    .setChoiceValues(['Каждый день', 'Несколько раз в неделю', 'Иногда', 'Почти не играю']).setRequired(true);
  form.addCheckboxItem().setTitle('В какие игры вы играете чаще всего?')
    .setChoiceValues(['RPG / приключения', 'Данжи и рогалики (как Soul Knight)', 'MOBA (как Mobile Legends)', 'Шутеры', 'Стратегии', 'Казуальные / головоломки'])
    .showOtherOption(true);
  form.addMultipleChoiceItem().setTitle('Как вы познакомились с Sky Arc?')
    .setChoiceValues(['Играл(а) на телефоне', 'Играл(а) на планшете', 'Играл(а) на компьютере', 'Видел(а) только видео или скриншоты']).setRequired(true);
  form.addScaleItem().setTitle('Общее впечатление от игры').setBounds(1, 10).setLabels('Совсем не понравилась', 'Очень понравилась').setRequired(true);
  form.addCheckboxItem().setTitle('Что понравилось больше всего?')
    .setChoiceValues(['Графика и персонажи', 'Бои и навыки', 'Герои и их прокачка', 'Режимы кристалла и боссы', 'Питомцы и маунты', 'Лобби и город', 'Музыка и звуки'])
    .showOtherOption(true);
  form.addScaleItem().setTitle('Насколько удобно управление?').setBounds(1, 5).setLabels('Неудобно', 'Очень удобно');
  form.addMultipleChoiceItem().setTitle('Было ли понятно, что делать, с первого входа (обучение)?')
    .setChoiceValues(['Да, всё понятно', 'В целом понятно', 'Не очень понятно', 'Совсем непонятно', 'Не играл(а)']);
  form.addMultipleChoiceItem().setTitle('Как игра работала на вашем устройстве?')
    .setChoiceValues(['Плавно, без тормозов', 'Иногда подтормаживала', 'Часто тормозила', 'Не запустилась', 'Не играл(а)']);
  form.addMultipleChoiceItem().setTitle('Хотели бы вы, чтобы Sky Arc вышла в Google Play / App Store?')
    .setChoiceValues(['Да, очень', 'Скорее да', 'Пока не знаю', 'Нет']).setRequired(true);
  form.addMultipleChoiceItem().setTitle('Стали бы вы играть в неё регулярно?')
    .setChoiceValues(['Каждый день', 'Несколько раз в неделю', 'Иногда', 'Нет']).setRequired(true);
  form.addMultipleChoiceItem().setTitle('Хотели бы вы играть вместе с друзьями (кооператив до 5 игроков)?')
    .setChoiceValues(['Да', 'Возможно', 'Нет, люблю играть один(одна)']);
  form.addScaleItem().setTitle('Насколько вероятно, что вы посоветуете игру другу?').setBounds(0, 10).setLabels('Точно нет', 'Обязательно посоветую').setRequired(true);
  form.addParagraphTextItem().setTitle('Что мешало или не понравилось?').setHelpText('Ошибки, неудобства, что было скучно или сложно');
  form.addParagraphTextItem().setTitle('Что добавить в игру в первую очередь?').setHelpText('Новые герои, режимы, события, что угодно');

  Logger.log('Редактировать форму: ' + form.getEditUrl());
  Logger.log('Ссылка для игроков: ' + form.getPublishedUrl());
}
