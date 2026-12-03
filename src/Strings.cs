namespace Dopomoha
{
    /// <summary>All text that a person sees. Ukrainian only. Tests check this class.</summary>
    public static class T
    {
        public const string AppName = "Допомога";
        public const string Ok = "Гаразд";
        public const string Yes = "Так";
        public const string No = "Ні";
        public const string Cancel = "Скасувати";

        // Main window (the person who needs help)
        public const string ParentTitle = "Допомога з комп'ютером";
        public const string ParentIntro = "Зателефонуйте помічнику і натисніть зелену кнопку.";
        public const string RelaunchAsAdmin = "Перезапустити від імені адміністратора";
        public const string AddDesktopShortcut = "Додати ярлик на робочий стіл для всіх користувачів";
        public const string StartWithWindows = "Запускати разом з Windows для всіх користувачів";
        public const string AddFirewallRules = "Додати правила брандмауера для всіх мереж";
        public static string FirewallRuleName(int port) => "Допомога (вхідний TCP " + port + ")";
        public const string FirewallRuleDescription = "Дозволяє комп'ютеру отримувача з'єднатися з вікном «Надати допомогу».";
        public const string AskHelp = "Попросити допомоги";
        public const string ParentConsent = "Помічник бачитиме ваш екран і керуватиме мишею та клавіатурою, доки ви не натиснете «Завершити допомогу».";
        public const string SetupFailed = "Не вдалося виконати дію. Потрібні права адміністратора.";
        public const string FirewallFailed = "Не вдалося додати правило брандмауера. Якщо в Безпеці Windows увімкнено «Блокувати всі вхідні з'єднання», вимкніть це і спробуйте ще раз.";
        public const string YourCode = "Ваш код:";
        public const string ReadCodeAloud = "Продиктуйте цей код помічнику по телефону.";
        public const string Connecting = "З'єднуюся з помічником…";
        public const string HelperNotAnswering = "Помічник ще не відповідає. Пробую ще раз…";
        public const string WaitingForCode = "З'єднано. Чекаю, поки помічник введе код…";
        public const string HelpFinished = "Допомогу завершено.";
        public const string CodeRejected = "Код не підійшов. Натисніть кнопку «Попросити допомоги» ще раз.";
        public const string HelperDeclined = "Помічник не прийняв запит, або з'єднання перервалося. Спробуйте ще раз.";
        public const string CouldNotConnect = "Не вдалося з'єднатися з помічником. Перевірте Інтернет і спробуйте пізніше.";
        public const string NoAddress = "Програму ще не налаштовано: невідома адреса помічника. Попросіть помічника налаштувати програму.";
        public const string BeingHelped = "Помічник зараз керує вашим комп'ютером";
        public const string StopHelp = "Завершити допомогу";

        // Settings
        public const string SettingsLink = "Налаштування";
        public const string SettingsTitle = "Налаштування";
        public const string HelperAddressLabel = "Адреса комп'ютера помічника в Інтернеті та порт.\nНаприклад: myhome.ddns.net:47821 або 93.184.216.34:47821";
        public const string Save = "Зберегти";
        public const string BadAddress = "Адресу введено неправильно. Приклад: myhome.ddns.net:47821";

        // Support window (the helper)
        public const string ProvideSupport = "Надати допомогу";
        public static string Listening(int port) => "Очікую на запит про допомогу (порт TCP " + port + ").";
        public static string PortBusy(int port) => "Не вдалося відкрити порт " + port + ". Можливо, його вже використовує інша програма.";
        public const string Retry = "Спробувати ще раз";
        public const string SessionActive = "Триває сеанс допомоги.";
        public const string RouterHeading = "Налаштуйте роутер (один раз)";
        public const string RouterStep1 = "Відкрийте сторінку роутера в браузері (зазвичай 192.168.0.1 або 192.168.1.1) і увійдіть.";
        public const string RouterStep2 = "Знайдіть розділ переадресації портів. Він може називатися Port Forwarding, Virtual Server або NAT.";
        public static string RouterStep3(int port, string localAddresses) =>
            "Додайте правило: протокол TCP, зовнішній і внутрішній порт " + port + ", адреса " + localAddresses + " (цей комп'ютер).";
        public const string RouterStep4 = "Закріпіть за цим комп'ютером постійну адресу (резервування адреси в розділі DHCP).";
        public const string RouterStep5 = "Увімкніть DDNS на роутері або дізнайтеся зовнішню адресу роутера. На комп'ютері отримувача введіть її з портом у «Налаштування».";
        public const string RouterStep6 = "Якщо Windows запитає про брандмауер, дозвольте доступ.";
        public const string NoLocalAddress = "невідома";
        public const string CodeHeading = "Код від отримувача";
        public const string Connect = "Підключитися";
        public const string Decline = "Відхилити запит";
        public const string EnterSixDigits = "Код має містити 6 цифр.";
        public const string WaitingForRequest = "Код введено. Чекаю на запит від отримувача…";
        public static string RequestArrived(string ip) => "Отримувач просить допомоги (адреса " + ip + "). Введіть код і натисніть «Підключитися».";
        public const string RequestCancelled = "Отримувач скасував запит.";
        public const string CheckingCode = "Перевіряю код…";
        public static string WrongCode(int left) => "Неправильний код. Залишилося спроб: " + left + ".";
        public const string WrongCodeFinal = "Код не підійшов тричі. Попросіть отримувача натиснути кнопку «Попросити допомоги» ще раз.";
        public const string LostDuringCode = "З'єднання перервалося. Попросіть отримувача натиснути кнопку ще раз.";

        // Viewer (helper)
        public static string ViewerTitle(string ip) => "Екран отримувача (" + ip + ")";
        public const string EndSession = "Завершити сеанс";
        public const string FullScreen = "На весь екран";
        public const string ExitFullScreen = "Вийти з повного екрана";
        public const string ViewerHint = "Клавіатура та буфер обміну передаються, коли це вікно активне.";
        public const string WaitingForPicture = "Чекаю на зображення екрана…";
        public const string EndedByParent = "Отримувач завершив сеанс допомоги.";
        public const string ConnectionLost = "З'єднання перервалося.";

        // Text box menu
        public const string MenuCut = "Вирізати";
        public const string MenuCopy = "Копіювати";
        public const string MenuPaste = "Вставити";
        public const string MenuSelectAll = "Виділити все";

        // Errors
        public const string UnexpectedError = "Сталася неочікувана помилка. Закрийте програму і відкрийте її знову.";
    }
}
