import React, { useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { getCurrentWindow } from "@tauri-apps/api/window";
import {
    Bot,
    Calculator,
    CircleHelp,
    Cpu,
    Database,
    FolderClosed,
    Gamepad2,
    Home,
    Keyboard,
    LayoutGrid,
    Maximize2,
    Minus,
    Moon,
    Puzzle,
    Search,
    Settings2,
    Sparkles,
    Sun,
    Trash2,
    Upload,
    UserRound,
    Wrench,
    X,
    type LucideIcon,
} from "lucide-react";
import {
    blankSnapshot,
    blankStatus,
    type Page,
    type Settings,
    type Snapshot,
    type Status,
} from "./types";
import { call, IconButton, Toast } from "./ui";
import {
    CollectionsPage,
    Dashboard,
    FixPage,
    LibraryPage,
    SettingsPage,
    TrashPage,
} from "./pages";
import {
    HoYoLabPage,
    Live2DPage,
    MacroPage,
    PluginsPage,
    ResourcePage,
    StarLuxePage,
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
    savePrefs: (prefs: Partial<Settings>, message?: string) => Promise<void>;
    setData: (data: Snapshot) => void;
    notify: (message: string, error?: boolean) => void;
    setTheme: (nextDark?: boolean) => void;
    search: string;
    setSearch: (s: string) => void;
    droppedPaths: string[];
    clearDroppedPaths: () => void;
    previewBg: string | null;
    setPreviewBg: (path: string | null) => void;
    previewOpacity: number | null;
    setPreviewOpacity: (value: number | null) => void;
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
    const [sidebar, setSidebar] = useState(
        localStorage.getItem("hoyo-sidebar") !== "collapsed",
    );
    const [dragging, setDragging] = useState(false);
    const [droppedPaths, setDroppedPaths] = useState<string[]>([]);
    const [previewBg, setPreviewBg] = useState<string | null>(null);
    const [previewOpacity, setPreviewOpacity] = useState<number | null>(null);
    const [bgUrl, setBgUrl] = useState("");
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

    const applySnapshot = (snapshot: Snapshot) => {
        setData(snapshot);
        if (snapshot.settings.theme === "light" || snapshot.settings.theme === "dark") {
            setDark(snapshot.settings.theme !== "light");
        }
        setSidebar(!snapshot.settings.sidebarCollapsed);
    };

    useEffect(() => {
        call<Snapshot>("snapshot")
            .then((snapshot) => {
                applySnapshot(snapshot);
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
        let unlisten: (() => void) | undefined;
        getCurrentWindow()
            .onDragDropEvent((event) => {
                const payload = event.payload;
                if (payload.type === "enter" || payload.type === "over") {
                    setDragging(true);
                } else if (payload.type === "leave") {
                    setDragging(false);
                } else if (payload.type === "drop") {
                    setDragging(false);
                    const paths = payload.paths?.filter(Boolean) || [];
                    if (paths.length) {
                        setDroppedPaths((old) => [...new Set([...old, ...paths])]);
                        setPage((cur) => (isLibrary(cur) ? cur : "library"));
                    }
                }
            })
            .then((fn) => {
                unlisten = fn;
            })
            .catch(() => {});
        return () => {
            if (unlisten) unlisten();
        };
    }, []);

    useEffect(() => {
        document.documentElement.dataset.theme = dark ? "dark" : "light";
        localStorage.setItem("hoyo-theme", dark ? "dark" : "light");
    }, [dark]);

    useEffect(() => {
        localStorage.setItem("hoyo-sidebar", sidebar ? "expanded" : "collapsed");
    }, [sidebar]);

    const activeBgPath =
        previewBg !== null ? previewBg : data.settings.backgroundImage || "";
    const activeOpacity =
        previewOpacity !== null
            ? previewOpacity
            : data.settings.backgroundOpacity || 0.82;

    useEffect(() => {
        let active = true;
        if (!activeBgPath) {
            setBgUrl("");
            return;
        }
        call<string>("image_data", { path: activeBgPath })
            .then((url) => {
                if (active) setBgUrl(url);
            })
            .catch(() => {
                if (active) setBgUrl("");
            });
        return () => {
            active = false;
        };
    }, [activeBgPath]);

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
        if (result) applySnapshot(result);
        else
            call<Snapshot>("snapshot")
                .then(applySnapshot)
                .catch(() => {});
    }

    async function savePrefs(prefs: Partial<Settings>, message?: string) {
        setData((old) => ({
            ...old,
            settings: { ...old.settings, ...prefs },
        }));
        try {
            const result = await call<Snapshot>("save_ui_prefs", { prefs });
            if (result) setData(result);
            if (message) notify(message);
        } catch (e) {
            notify(String(e), true);
        }
    }

    function setTheme(nextDark?: boolean) {
        const value = nextDark ?? !dark;
        setDark(value);
        void savePrefs({ theme: value ? "dark" : "light" });
    }

    function toggleSidebar() {
        const next = !sidebar;
        setSidebar(next);
        void savePrefs({ sidebarCollapsed: !next });
    }

    const ctx: AppContext = {
        data,
        status,
        busy,
        dark,
        go,
        run,
        mutate,
        savePrefs,
        setData: applySnapshot,
        notify,
        setTheme,
        search,
        setSearch,
        droppedPaths,
        clearDroppedPaths: () => setDroppedPaths([]),
        previewBg,
        setPreviewBg,
        previewOpacity,
        setPreviewOpacity,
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

    const shellStyle = bgUrl
        ? ({
              "--surface-alpha": String(Math.min(1, Math.max(0.2, activeOpacity))),
          } as React.CSSProperties)
        : undefined;

    return (
        <div
            className={`app-shell ${sidebar ? "" : "collapsed"} ${bgUrl ? "has-wallpaper" : ""}`}
            style={shellStyle}
        >
            {bgUrl && (
                <div className="app-wallpaper" aria-hidden="true">
                    <img src={bgUrl} alt="" />
                </div>
            )}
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
                        onClick={toggleSidebar}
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
                                    <Icon size={17} strokeWidth={1.8} />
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
                            <Gamepad2 size={16} />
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
                        <Search size={16} />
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
                            onClick={() => ctx.setTheme()}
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
                        <span>Kéo-thả ZIP/thư mục để nhập mod</span>
                        <span>v3.0.0</span>
                    </span>
                </footer>
            </div>
            {dragging && (
                <div className="drag-overlay" aria-hidden="true">
                    <div className="drag-overlay-card">
                        <Upload size={34} />
                        <strong>Thả vào đây để nhập mod</strong>
                        <p>Hỗ trợ nhiều thư mục hoặc file ZIP cùng lúc</p>
                    </div>
                </div>
            )}
            {toast && <Toast {...toast} onClose={() => setToast(null)} />}
        </div>
    );
}

createRoot(document.getElementById("root")!).render(
    <React.StrictMode>
        <App />
    </React.StrictMode>,
);
