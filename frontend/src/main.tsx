import React, { useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { getCurrentWindow } from "@tauri-apps/api/window";
import {
    Activity,
    Archive,
    Box,
    ChevronDown,
    CircleHelp,
    Cpu,
    Database,
    FolderClosed,
    Gamepad2,
    Home,
    Layers,
    LayoutGrid,
    Library,
    Maximize2,
    Minus,
    Moon,
    Package,
    Puzzle,
    Search,
    Settings2,
    Sparkles,
    Sun,
    Swords,
    Trash2,
    UserRound,
    Wrench,
    X,
    Bot,
    Keyboard,
    Calculator,
    ExternalLink,
    type LucideIcon,
} from "lucide-react";
import {
    blankSnapshot,
    blankStatus,
    type Snapshot,
    type Status,
    type Page,
} from "./types";
import { call, IconButton, Toast } from "./ui";
import {
    Dashboard,
    LibraryPage,
    CollectionsPage,
    TrashPage,
    FixPage,
    SettingsPage,
} from "./pages";
import {
    MacroPage,
    StarLuxePage,
    HoYoLabPage,
    ResourcePage,
    Live2DPage,
    PluginsPage,
    SystemPage,
} from "./utility-pages";
import "./styles.css";

const nav: {
    label: string;
    items: { id: Page; label: string; icon: LucideIcon }[];
}[] = [
    {
        label: "Launcher",
        items: [
            { id: "home", label: "Tổng quan", icon: Home },
            { id: "library", label: "Thư viện mod", icon: LayoutGrid },
            { id: "collections", label: "Bộ sưu tập", icon: FolderClosed },
        ],
    },
    {
        label: "Công cụ",
        items: [
            { id: "fix", label: "Fix Mods", icon: Wrench },
            { id: "macro", label: "Macro", icon: Keyboard },
            { id: "starluxe", label: "StarLuxe", icon: Sparkles },
            { id: "plugins", label: "Plugin", icon: Puzzle },
            { id: "live2d", label: "Live2D", icon: Bot },
        ],
    },
    {
        label: "Tiện ích",
        items: [
            { id: "hoyolab", label: "HoYoLAB", icon: UserRound },
            { id: "database", label: "Cơ sở dữ liệu", icon: Database },
            { id: "calculator", label: "Dự tính bồi dưỡng", icon: Calculator },
        ],
    },
    {
        label: "Hệ thống",
        items: [
            { id: "settings", label: "Cài đặt", icon: Settings2 },
            { id: "trash", label: "Thùng rác", icon: Trash2 },
            { id: "system", label: "Thông tin hệ thống", icon: Cpu },
        ],
    },
];
const isLibrary = (p: Page) =>
    ["library", "characters", "weapons", "effects", "unsorted"].includes(p);
export type AppContext = {
    data: Snapshot;
    status: Status;
    busy: boolean;
    dark: boolean;
    go: (p: Page) => void;
    run: <T>(
        command: string,
        args?: Record<string, unknown>,
        success?: string,
    ) => Promise<T | undefined>;
    mutate: (
        command: string,
        args?: Record<string, unknown>,
        message?: string,
    ) => Promise<void>;
    setData: (data: Snapshot) => void;
    notify: (message: string, error?: boolean) => void;
    setTheme: () => void;
    search: string;
    setSearch: (s: string) => void;
};

function App() {
    const [page, setPage] = useState<Page>("home");
    const [data, setData] = useState(blankSnapshot);
    const [status, setStatus] = useState(blankStatus);
    const [search, setSearch] = useState("");
    const [busy, setBusy] = useState(false);
    const [toast, setToast] = useState<{
        message: string;
        error: boolean;
    } | null>(null);
    const [dark, setDark] = useState(
        localStorage.getItem("hoyo-theme") !== "light",
    );
    const [sidebar, setSidebar] = useState(true);
    const content = useRef<HTMLDivElement>(null);
    const timer = useRef<number | undefined>(undefined);
    const notify = (message: string, error = false) => {
        setToast({ message, error });
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(
            () => setToast(null),
            error ? 9000 : 4500,
        );
    };
    useEffect(() => {
        call<Snapshot>("snapshot")
            .then((snapshot) => {
                setData(snapshot);
                if (snapshot.startupWarning) notify(snapshot.startupWarning, true);
            })
            .catch((e) => notify(String(e), true));
        const refresh = () =>
            call<Status>("game_status")
                .then(setStatus)
                .catch(() => {});
        refresh();
        const t = window.setInterval(refresh, 2500);
        return () => window.clearInterval(t);
    }, []);
    useEffect(() => {
        document.documentElement.dataset.theme = dark ? "dark" : "light";
        localStorage.setItem("hoyo-theme", dark ? "dark" : "light");
    }, [dark]);
    function go(destination: Page) {
        setPage(destination);
        setSearch("");
        content.current?.scrollTo(0, 0);
    }
    async function run<T>(
        command: string,
        args: Record<string, unknown> = {},
        success?: string,
    ): Promise<T | undefined> {
        setBusy(true);
        try {
            const result = await call<T>(command, args);
            if (success) notify(success);
            return result;
        } catch (e) {
            notify(String(e), true);
            return undefined;
        } finally {
            setBusy(false);
        }
    }
    async function mutate(
        command: string,
        args: Record<string, unknown> = {},
        message?: string,
    ) {
        const result = await run<Snapshot>(command, args, message);
        if (result) setData(result);
        else
            call<Snapshot>("snapshot")
                .then(setData)
                .catch(() => {});
    }
    const ctx: AppContext = {
        data,
        status,
        busy,
        dark,
        go,
        run,
        mutate,
        setData,
        notify,
        setTheme: () => setDark((v) => !v),
        search,
        setSearch,
    };
    const title =
        nav
            .flatMap((g) => g.items)
            .find((n) => n.id === (isLibrary(page) ? "library" : page))
            ?.label || "Tổng quan";
    const win = () => getCurrentWindow();
    const windowAction = (action: () => Promise<unknown>) =>
        action().catch(() => {});
    let body;
    if (isLibrary(page)) body = <LibraryPage ctx={ctx} page={page} />;
    else
        switch (page) {
            case "home":
                body = <Dashboard ctx={ctx} />;
                break;
            case "collections":
                body = <CollectionsPage ctx={ctx} />;
                break;
            case "fix":
                body = <FixPage ctx={ctx} />;
                break;
            case "macro":
                body = <MacroPage ctx={ctx} />;
                break;
            case "starluxe":
                body = <StarLuxePage ctx={ctx} />;
                break;
            case "hoyolab":
                body = <HoYoLabPage ctx={ctx} />;
                break;
            case "database":
            case "calculator":
                body = (
                    <ResourcePage
                        ctx={ctx}
                        calculator={page === "calculator"}
                    />
                );
                break;
            case "live2d":
                body = <Live2DPage ctx={ctx} />;
                break;
            case "plugins":
                body = <PluginsPage ctx={ctx} />;
                break;
            case "trash":
                body = <TrashPage ctx={ctx} />;
                break;
            case "settings":
                body = <SettingsPage ctx={ctx} />;
                break;
            case "system":
                body = <SystemPage ctx={ctx} />;
                break;
        }
    return (
        <div className={`app-shell ${sidebar ? "" : "collapsed"}`}>
            <aside className="sidebar">
                <div className="brand" data-tauri-drag-region>
                    <img src="/app-icon.png" alt="" />
                    <div>
                        <strong>HoYo Launcher</strong>
                        <small>MOD MANAGER</small>
                    </div>
                    <button
                        title="Thu gọn thanh điều hướng"
                        aria-label="Thu gọn thanh điều hướng"
                        className="sidebar-collapse"
                        onClick={() => setSidebar((v) => !v)}
                    >
                        <LayoutGrid size={15} />
                    </button>
                </div>
                <div className="nav-scroll">
                    {nav.map((group) => (
                        <div className="nav-group" key={group.label}>
                            <div className="nav-label">{group.label}</div>
                            {group.items.map(({ id, label, icon: Icon }) => (
                                <button
                                    key={id}
                                    title={label}
                                    className={`nav-item ${id === page || (id === "library" && isLibrary(page)) ? "selected" : ""}`}
                                    onClick={() => go(id)}
                                >
                                    <Icon size={18} strokeWidth={1.8} />
                                    <span>{label}</span>
                                    {id === "trash" &&
                                        data.trash.length > 0 && (
                                            <small>{data.trash.length}</small>
                                        )}
                                </button>
                            ))}
                        </div>
                    ))}
                </div>
                <div className="sidebar-bottom">
                    <div className="version-mark">
                        <span className="version-icon">
                            <Gamepad2 size={17} />
                        </span>
                        <div>
                            <strong>Genshin Impact</strong>
                            <small>
                                {status.running
                                    ? "Đang chạy"
                                    : "Chưa khởi chạy"}
                            </small>
                        </div>
                        <span
                            className={`status-dot ${status.running ? "green" : ""}`}
                        />
                    </div>
                </div>
            </aside>
            <div className="workspace">
                <header className="topbar" data-tauri-drag-region>
                    <div className="breadcrumbs" data-tauri-drag-region>
                        <span>Workspace</span>
                        <span className="crumb-divider">/</span>
                        <strong>{title}</strong>
                    </div>
                    <form
                        className="global-search"
                        onSubmit={(e) => {
                            e.preventDefault();
                            setPage("library");
                        }}
                    >
                        <Search size={17} />
                        <input
                            aria-label="Tìm kiếm mod"
                            placeholder="Tìm kiếm mod..."
                            value={search}
                            onChange={(e) => {
                                setSearch(e.target.value);
                                if (!isLibrary(page)) setPage("library");
                            }}
                        />
                        <kbd>⌕</kbd>
                    </form>
                    <div className="topbar-actions">
                        <IconButton
                            icon={dark ? Sun : Moon}
                            title={dark ? "Giao diện sáng" : "Giao diện tối"}
                            onClick={ctx.setTheme}
                        />
                        <IconButton
                            icon={CircleHelp}
                            title="Hướng dẫn thiết lập"
                            onClick={() => go("settings")}
                        />
                    </div>
                    <div className="window-controls">
                        <button
                            aria-label="Thu nhỏ"
                            onClick={() => windowAction(() => win().minimize())}
                        >
                            <Minus size={16} />
                        </button>
                        <button
                            aria-label="Phóng to"
                            onClick={() =>
                                windowAction(() => win().toggleMaximize())
                            }
                        >
                            <Maximize2 size={14} />
                        </button>
                        <button
                            className="close-window"
                            aria-label="Đóng launcher"
                            onClick={() => windowAction(() => win().close())}
                        >
                            <X size={18} />
                        </button>
                    </div>
                </header>
                <main ref={content} className="content">
                    {body}
                </main>
                <footer className="statusbar">
                    <span>
                        <span
                            className={`status-dot ${data.configured ? "green" : ""}`}
                        />
                        {data.configured
                            ? "Kho dữ liệu đã kết nối"
                            : "Chờ thiết lập kho dữ liệu"}
                    </span>
                    <span className="statusbar-end">
                        {busy && (
                            <span className="loading-dot">Đang xử lý...</span>
                        )}
                        <span>Rust · Tauri</span>
                        <span>v3.0.0</span>
                    </span>
                </footer>
            </div>
            {toast && <Toast {...toast} onClose={() => setToast(null)} />}
        </div>
    );
}

createRoot(document.getElementById("root")!).render(
    <React.StrictMode>
        <App />
    </React.StrictMode>,
);
