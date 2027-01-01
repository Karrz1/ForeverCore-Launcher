using System.Collections.Generic;
using WowForeverLauncher.Core.Localization;
namespace WowForeverLauncher.App;
internal static class RaidStrings
{
    private static readonly Dictionary<string,string[]> Labels = new()
    {
        ["look.allure.tip"] = new[] { "A sunlit painting of a falconer and her hawk.", "Залитый солнцем портрет сокольничей с ястребом.", "Une peinture ensoleillée de la fauconnière et de son rapace.", "Una pintura soleada de la halconera y su ave.", "阳光下驯鹰女猎手与猎鹰的画像。", "햇살 속 매사냥꾼과 매를 그린 그림.", "陽光下馴鷹女獵人與獵鷹的畫像。" },
        ["set.motion"] = new[] { "Moving background (turn off on slow PCs)", "Живой фон (выключите на слабом ПК)", "Fond animé (à couper sur un PC lent)", "Fondo animado (apágalo en PC lentos)", "动态背景（低配电脑请关闭）", "움직이는 배경 (느린 PC에서는 끄기)", "動態背景（低階電腦請關閉）" },
        ["update.available"] = new[] { "Update available", "Доступно обновление", "Mise à jour disponible", "Actualización disponible", "有可用更新", "업데이트 가능", "有可用的更新" },
        ["join.code.help"] = new[] { "Ask your friend to open {0} → {1} and send you their invitation code.", "Попросите друга открыть «{0}» → «{1}» и прислать вам код приглашения.", "Demandez à votre ami d’ouvrir « {0} » → « {1} » et de vous envoyer son code d’invitation.", "Pídele a tu amigo que abra «{0}» → «{1}» y te envíe su código de invitación.", "请好友打开“{0}” → “{1}”，然后把邀请码发给你。", "친구에게 ‘{0}’ → ‘{1}’ 메뉴를 열고 초대 코드를 보내 달라고 하세요.", "請好友開啟「{0}」→「{1}」，然後把邀請碼傳給你。" },
        ["join.code.placeholder"] = new[] { "Invitation code", "Код приглашения", "Code d’invitation", "Código de invitación", "邀请码", "초대 코드", "邀請碼" },
        ["realm"] = new[] { "Change realm", "Сменить мир", "Changer de royaume", "Cambiar de reino", "切换服务器", "서버 변경", "切換伺服器" },
        ["tools"] = new[] { "Quick tools", "Инструменты", "Outils rapides", "Herramientas rápidas", "快捷工具", "빠른 도구", "快捷工具" },
        ["news"] = new[] { "Latest news", "Последние новости", "Dernières nouvelles", "Últimas noticias", "最新消息", "최신 소식", "最新消息" },
        ["server"] = new[] { "Server tools", "Управление сервером", "Outils serveur", "Herramientas del servidor", "服务器工具", "서버 도구", "伺服器工具" },
        ["community"] = new[] { "Community & support", "Помощь и обсуждения", "Communauté et assistance", "Comunidad y asistencia", "社区与支持", "커뮤니티 및 지원", "社群與支援" },
        ["search"] = new[] { "Search by version or patch text", "Поиск по версии или тексту", "Rechercher une version ou du texte", "Buscar por versión o texto", "搜索版本或更新内容", "버전 또는 패치 내용 검색", "搜尋版本或更新內容" },
        ["empty"] = new[] { "No matching releases", "Совпадений нет", "Aucune version correspondante", "No hay versiones coincidentes", "没有匹配的版本", "일치하는 버전 없음", "沒有符合的版本" },
        ["hardware"] = new[] { "Model & performance", "Модель и производительность", "Modèle et performances", "Modelo y rendimiento", "模型与性能", "모델 및 성능", "模型與效能" },
        ["actions"] = new[] { "Actions", "Управление", "Actions", "Acciones", "操作", "작업", "操作" },
        ["launch.group"] = new[] { "Game launch", "Запуск игры", "Lancement du jeu", "Inicio del juego", "游戏启动", "게임 실행", "遊戲啟動" },
        ["launch.edit"] = new[] { "Configure launch method…", "Настроить способ запуска…", "Configurer le lancement…", "Configurar el inicio…", "配置启动方式…", "실행 방식 설정…", "設定啟動方式…" },
        ["launch.title"] = new[] { "Game launch method", "Способ запуска игры", "Mode de lancement du jeu", "Método de inicio del juego", "游戏启动方式", "게임 실행 방식", "遊戲啟動方式" },
        ["launch.intro"] = new[] { "Leave the command empty to launch directly, or choose a tool and edit its command. {exe} is the game executable, {args} its arguments and {gameDir} its folder.", "Оставьте команду пустой для прямого запуска или выберите программу и настройте команду. {exe} — файл игры, {args} — аргументы, {gameDir} — папка игры.", "Laissez la commande vide pour lancer le jeu directement, ou choisissez un outil et modifiez sa commande. {exe} est l’exécutable, {args} ses arguments et {gameDir} le dossier du jeu.", "Deja el comando vacío para iniciar el juego directamente o elige una herramienta y edita su comando. {exe} es el ejecutable, {args} sus argumentos y {gameDir} la carpeta del juego.", "直接启动时请将命令留空，也可以选择工具并编辑其命令。{exe} 表示游戏程序，{args} 表示启动参数，{gameDir} 表示游戏目录。", "직접 실행하려면 명령을 비워 두세요. 도구를 선택하고 명령을 수정할 수도 있습니다. {exe}는 게임 실행 파일, {args}는 인수, {gameDir}은 게임 폴더입니다.", "直接啟動時請將指令留空，也可以選擇工具並編輯其指令。{exe} 表示遊戲程式，{args} 表示啟動參數，{gameDir} 表示遊戲資料夾。" },
        ["launch.preset"] = new[] { "Launch preset", "Шаблон запуска", "Profil de lancement", "Perfil de inicio", "启动预设", "실행 프리셋", "啟動預設" },
        ["launch.native"] = new[] { "Launch directly", "Прямой запуск", "Lancement direct", "Inicio directo", "直接启动", "직접 실행", "直接啟動" },
        ["launch.custom"] = new[] { "Custom command", "Своя команда", "Commande personnalisée", "Comando personalizado", "自定义命令", "사용자 지정 명령", "自訂指令" },
        ["launch.direct"] = new[] { "Launches directly", "Прямой запуск", "Lancement direct", "Inicio directo", "直接启动", "직접 실행", "直接啟動" },
        ["launch.with"] = new[] { "Launches with {0}", "Запуск через {0}", "Lancement via {0}", "Se inicia con {0}", "使用 {0} 启动", "{0}(으)로 실행", "使用 {0} 啟動" },
        ["realm.action.remote"] = new[] { "Select the local realm to manage its server.", "Выберите локальный мир для управления сервером.", "Sélectionnez le royaume local pour gérer le serveur.", "Selecciona el reino local para gestionar el servidor.", "请选择本机服务器以进行管理。", "관리할 로컬 서버를 선택하세요.", "請選擇本機伺服器以進行管理。" },
        ["realm.action.folder"] = new[] { "Choose a local server folder first.", "Сначала выберите папку сервера.", "Choisissez d’abord le dossier du serveur local.", "Primero selecciona la carpeta del servidor local.", "请先选择本地服务器文件夹。", "먼저 로컬 서버 폴더를 선택하세요.", "請先選擇本機伺服器資料夾。" },
        ["realm.action.busy"] = new[] { "Wait for the current operation to finish.", "Дождитесь завершения операции.", "Attendez la fin de l’opération.", "Espera a que termine la operación.", "请等待当前操作完成。", "현재 작업이 끝날 때까지 기다리세요.", "請等待目前的操作完成。" },
        ["realm.action.game"] = new[] { "Close the game before starting or stopping the server.", "Перед запуском или остановкой сервера закройте игру.", "Fermez le jeu avant de démarrer ou arrêter le serveur.", "Cierra el juego antes de iniciar o detener el servidor.", "启动或停止服务器前请关闭游戏。", "서버를 시작하거나 중지하기 전에 게임을 종료하세요.", "啟動或停止伺服器前請關閉遊戲。" },
    };
    public static string T(string key) => Labels[key][Localizer.Current.Language switch { "ru"=>1, "fr"=>2, "es"=>3, "zh"=>4, "ko"=>5, "zh-TW"=>6, _=>0 }];
}
