import { useEffect, useMemo, useState } from "react";
import {
    Activity,
    Archive,
    ArrowDownToLine,
    ArrowRight,
    Box,
    Check,
    CheckCircle2,
    CircleAlert,
    Clock,
    Download,
    FolderClosed,
    FolderOpen,
    Gamepad2,
    Grid2X2,
    LayoutGrid,
    Layers,
    List,
    Package,
    Pin,
    Play,
    Plus,
    RefreshCw,
    RotateCcw,
    Search,
    Settings2,
    ShieldCheck,
    Sparkles,
    Square,
    Swords,
    Trash2,
    UserRound,
    Wrench,
    X,
} from "lucide-react";
import type { AppContext } from "./main";
import {
    categories,
    type Category,
    type Page,
    type ModItem,
    type Snapshot,
    type Settings,
    type Issue,
    type OrFixStatus,
    type OrFixUpdateResult,
} from "./types";
import {
    Button,
    Empty,
    Field,
    IconButton,
    LocalImage,
    Modal,
    ModThumb,
    PageHeader,
    PathField,
    Section,
    Shortcut,
    Switch,
    Tag,
    call,
    choose,
} from "./ui";

const categoryIcons = {
    characters: UserRound,
    weapons: Swords,
    effects: Sparkles,
    unsorted: Archive,
};
const formatDate = (ts: number) =>
    ts ? new Date(ts > 1e12 ? ts : ts * 1000).toLocaleDateString("vi-VN") : "—";

export function Dashboard({ ctx }: { ctx: AppContext }) {
    const { data, status, go } = ctx;
    const active = data.mods.filter((m) => m.enabled).length;
    const pinned = data.mods.filter((m) => m.pinned);
    const ready = data.configured && data.gameReady && data.loaderReady;
    const recent = data.recent
        .map((r) => data.mods.find((m) => m.id === r.id))
        .filter((m): m is ModItem => !!m)
        .slice(0, 4);
    const checks = [
        { name: "Game Genshin Impact", ok: data.gameReady, path: data.settings.gameExe },
        { name: "3DMigoto Loader", ok: data.loaderReady, path: data.settings.loaderExe },
        { name: "Kho Data Mods", ok: data.configured, path: data.settings.dataPath },
    ];
    return (
        <div className="page dashboard">
            <PageHeader
                title="Tổng quan"
                description="Quản lý trò chơi và bộ sưu tập mod của bạn."
                actions={
                    <Button icon={Settings2} onClick={() => go("settings")}>
                        Cấu hình
                    </Button>
                }
            />
            <section className="hero">
                <LocalImage
                    path={data.settings.heroImage}
                    fallback="/cover.jpg"
                    className="hero-image"
                />
                <div className="hero-shade" />
                <div className="hero-content">
                    <div className="hero-status">
                        <span
                            className={`status-dot ${status.running ? "green" : ""}`}
                        />
                        {status.running
                            ? "Đang trong trò chơi"
                            : ready
                              ? "Sẵn sàng khởi chạy"
                              : "Cần thiết lập"}
                    </div>
                    <h2>
                        Genshin <span>Impact</span>
                    </h2>
                    <p>
                        {ready
                            ? "Đã kết nối trò chơi và 3DMigoto."
                            : !data.gameReady
                              ? "Chưa tìm thấy game. Mở Cài đặt để dò lại."
                              : "Kiểm tra 3DMigoto và kho mod trong Cài đặt."}
                    </p>
                    <div className="hero-actions">
                        <Button
                            variant="primary"
                            icon={status.running ? Square : Play}
                            disabled={ctx.busy || status.launching}
                            onClick={() => {
                                if (!ready && !status.running) {
                                    go("settings");
                                    return;
                                }
                                if (status.running) {
                                    if (
                                        window.confirm(
                                            "Kết thúc Genshin Impact?",
                                        )
                                    )
                                        void ctx.run(
                                            "stop_game",
                                            {},
                                            "Đã gửi yêu cầu kết thúc game",
                                        );
                                } else
                                    void ctx.run(
                                        "launch_game",
                                        {},
                                        "Đã khởi chạy game",
                                    );
                            }}
                        >
                            {status.launching
                                ? "Đang khởi chạy"
                                : status.running
                                  ? "Kết thúc game"
                                  : ready
                                    ? "Khởi chạy"
                                    : "Thiết lập launcher"}
                        </Button>
                        <Button
                            variant="secondary"
                            icon={LayoutGrid}
                            onClick={() => go("library")}
                        >
                            Thư viện mod
                        </Button>
                    </div>
                </div>
                <div className="hero-footer">
                    <Gamepad2 size={16} /> Windows <span> • </span> 3DMigoto
                </div>
            </section>
            <div className="metric-grid">
                <Metric
                    icon={Layers}
                    value={data.mods.length}
                    label="Tổng số mod"
                    onClick={() => go("library")}
                    tone="blue"
                />
                <Metric
                    icon={Activity}
                    value={active}
                    label="Mod đang bật"
                    onClick={() => go("library")}
                    tone="green"
                />
                <Metric
                    icon={FolderClosed}
                    value={data.collections.length}
                    label="Bộ sưu tập"
                    onClick={() => go("collections")}
                    tone="violet"
                />
            </div>
            <div className="dashboard-grid">
                <Section
                    title="Mod gần đây"
                    actions={
                        <button
                            className="text-button"
                            onClick={() => go("library")}
                        >
                            Xem tất cả <ArrowRight size={14} />
                        </button>
                    }
                >
                    {recent.length ? (
                        recent.map((item) => (
                            <div className="recent-row" key={item.id}>
                                <ModThumb
                                    item={item}
                                    className="recent-thumb"
                                />
                                <div>
                                    <strong>{item.name}</strong>
                                    <small>
                                        {item.entity ||
                                            categories[item.category]}
                                    </small>
                                </div>
                                <Switch
                                    checked={item.enabled}
                                    label={`Bật ${item.name}`}
                                    onChange={() =>
                                        void ctx.mutate("toggle_mod", {
                                            id: item.id,
                                            enabled: !item.enabled,
                                        })
                                    }
                                />
                            </div>
                        ))
                    ) : (
                        <Empty
                            icon={Package}
                            title="Chưa có hoạt động mod"
                            description="Các mod bạn bật hoặc tắt sẽ xuất hiện ở đây."
                            action={
                                <Button
                                    icon={Plus}
                                    onClick={() => go("library")}
                                >
                                    Thêm mod
                                </Button>
                            }
                        />
                    )}
                </Section>
                <Section
                    title="Trạng thái thiết lập"
                    actions={
                        <Tag kind={ready ? "green" : "amber"}>
                            {ready
                                ? "Hoàn tất"
                                : `${checks.filter((c) => c.ok).length}/${checks.length}`}
                        </Tag>
                    }
                >
                    <div className="setup-checks">
                        {checks.map((c) => (
                            <div className="check-row" key={c.name} title={c.path}>
                                <span
                                    className={`check-icon ${c.ok ? "good" : ""}`}
                                >
                                    {c.ok ? (
                                        <Check size={17} />
                                    ) : (
                                        <CircleAlert size={17} />
                                    )}
                                </span>
                                <span>
                                    <strong>{c.name}</strong>
                                    <small>
                                        {c.ok ? "Sẵn sàng" : "Cần kiểm tra"}
                                    </small>
                                </span>
                            </div>
                        ))}
                    </div>
                    <Button
                        variant="secondary"
                        icon={FolderOpen}
                        onClick={() => go("settings")}
                    >
                        Quản lý đường dẫn
                    </Button>
                </Section>
            </div>
            <Section title="Truy cập nhanh">
                <div className="shortcut-grid">
                    <Shortcut
                        icon={Pin}
                        title="Mod đã ghim"
                        description={`${pinned.length} mod yêu thích`}
                        onClick={() => go("library")}
                    />
                    <Shortcut
                        icon={Wrench}
                        title="Chẩn đoán mod"
                        description="Quét tệp và cấu hình"
                        onClick={() => go("fix")}
                    />
                    <Shortcut
                        icon={Sparkles}
                        title="StarLuxe"
                        description="Quản lý hiệu ứng ReShade"
                        onClick={() => go("starluxe")}
                    />
                </div>
            </Section>
        </div>
    );
}
function Metric({
    icon: Icon,
    value,
    label,
    onClick,
    tone,
}: {
    icon: typeof Layers;
    value: number;
    label: string;
    onClick: () => void;
    tone: string;
}) {
    return (
        <button className="metric" onClick={onClick}>
            <span className={`metric-icon ${tone}`}>
                <Icon size={22} />
            </span>
            <span className="metric-value">
                <strong>{value.toLocaleString("vi-VN")}</strong>
                <small>{label}</small>
            </span>
            <ArrowRight size={16} className="metric-arrow" />
        </button>
    );
}

export function LibraryPage({ ctx, page }: { ctx: AppContext; page: Page }) {
    const { data, busy, go, search, setSearch } = ctx;
    const [category, setCategory] = useState<Category | "all">(
        page === "library" ? "all" : (page as Category),
    );
    const [filter, setFilter] = useState("all");
    const [sort, setSort] = useState("name");
    const [entity, setEntity] = useState("");
    const [layout, setLayout] = useState<"grid" | "list">("grid");
    const [add, setAdd] = useState(false);
    const [newGroup, setNewGroup] = useState(false);
    const [groupName, setGroupName] = useState("");
    const [remove, setRemove] = useState<ModItem | null>(null);
    useEffect(() => {
        setCategory(page === "library" ? "all" : (page as Category));
        setEntity("");
    }, [page]);
    const filtered = useMemo(
        () =>
            data.mods
                .filter(
                    (m) =>
                        (category === "all" || m.category === category) &&
                        (!entity || m.entity === entity) &&
                        (!search ||
                            `${m.name} ${m.entity}`
                                .toLowerCase()
                                .includes(search.toLowerCase())) &&
                        (filter === "all" ||
                            (filter === "enabled" && m.enabled) ||
                            (filter === "disabled" && !m.enabled) ||
                            (filter === "pinned" && m.pinned)),
                )
                .sort((a, b) =>
                    sort === "enabled"
                        ? Number(b.enabled) - Number(a.enabled) ||
                          a.name.localeCompare(b.name)
                        : a.name.localeCompare(b.name),
                ),
        [data.mods, category, entity, search, filter, sort],
    );
    return (
        <div className="page">
            <PageHeader
                title="Thư viện mod"
                description="Sắp xếp, bật tắt và quản lý toàn bộ mod Genshin Impact."
                actions={
                    <>
                        <Button
                            icon={FolderOpen}
                            disabled={!data.configured}
                            onClick={() =>
                                void ctx.run("open_folder", {
                                    path: data.settings.dataPath,
                                })
                            }
                        >
                            Mở kho
                        </Button>
                        <Button
                            variant="primary"
                            icon={Plus}
                            onClick={() =>
                                data.configured ? setAdd(true) : go("settings")
                            }
                        >
                            Thêm mod
                        </Button>
                    </>
                }
            />
            <div className="category-tabs">
                <button
                    className={category === "all" ? "chosen" : ""}
                    onClick={() => {
                        setCategory("all");
                        setEntity("");
                    }}
                >
                    <LayoutGrid size={18} /> Tất cả{" "}
                    <span>{data.mods.length}</span>
                </button>
                {(Object.keys(categories) as Category[]).map((c) => {
                    const Icon = categoryIcons[c];
                    return (
                        <button
                            key={c}
                            className={category === c ? "chosen" : ""}
                            onClick={() => {
                                setCategory(c);
                                setEntity("");
                            }}
                        >
                            <Icon size={18} />
                            {categories[c]}
                            <span>
                                {
                                    data.mods.filter((m) => m.category === c)
                                        .length
                                }
                            </span>
                        </button>
                    );
                })}
            </div>
            <div className="library-toolbar">
                <div className="search-field">
                    <Search size={17} />
                    <input
                        placeholder="Tìm tên mod hoặc nhân vật"
                        value={search}
                        onChange={(e) => setSearch(e.target.value)}
                    />
                    {search && (
                        <IconButton
                            icon={X}
                            title="Xóa tìm kiếm"
                            onClick={() => setSearch("")}
                        />
                    )}
                </div>
                <select
                    aria-label="Lọc trạng thái"
                    value={filter}
                    onChange={(e) => setFilter(e.target.value)}
                >
                    <option value="all">Mọi trạng thái</option>
                    <option value="enabled">Đang bật</option>
                    <option value="disabled">Đang tắt</option>
                    <option value="pinned">Đã ghim</option>
                </select>
                <select
                    aria-label="Sắp xếp"
                    value={sort}
                    onChange={(e) => setSort(e.target.value)}
                >
                    <option value="name">Tên A–Z</option>
                    <option value="enabled">Đang bật trước</option>
                </select>
                <span className="toolbar-spacer" />
                <div className="segmented">
                    <IconButton
                        icon={Grid2X2}
                        title="Dạng lưới"
                        active={layout === "grid"}
                        onClick={() => setLayout("grid")}
                    />
                    <IconButton
                        icon={List}
                        title="Dạng danh sách"
                        active={layout === "list"}
                        onClick={() => setLayout("list")}
                    />
                </div>
            </div>
            {category !== "all" && category !== "unsorted" && (
                <div className="entity-bar">
                    <button
                        className={`chip ${!entity ? "selected" : ""}`}
                        onClick={() => setEntity("")}
                    >
                        Tất cả
                    </button>
                    {data.entities[category].map((name) => (
                        <button
                            key={name}
                            className={`chip ${entity === name ? "selected" : ""}`}
                            onClick={() => setEntity(name)}
                        >
                            {name}
                        </button>
                    ))}
                    <Button
                        variant="ghost"
                        icon={Plus}
                        onClick={() => {
                            setGroupName("");
                            setNewGroup(true);
                        }}
                    >
                        Thêm nhóm
                    </Button>
                </div>
            )}
            <div className="list-heading">
                <span>{filtered.length} mod</span>
                <span>{filtered.filter((m) => m.enabled).length} đang bật</span>
            </div>
            {filtered.length ? (
                <div
                    className={`mod-grid ${layout === "list" ? "list-layout" : ""}`}
                >
                    {filtered.map((item) => (
                        <article className="mod-card" key={item.id}>
                            <div className="mod-image">
                                <ModThumb item={item} />
                                <span
                                    className={`mod-state ${item.enabled ? "enabled" : ""}`}
                                >
                                    <span className="status-dot" />
                                    {item.enabled ? "Đang bật" : "Đang tắt"}
                                </span>
                            </div>
                            <div className="mod-info">
                                <div className="mod-title">
                                    <div>
                                        <h3 title={item.name}>{item.name}</h3>
                                        <small>
                                            {item.entity ||
                                                categories[item.category]}
                                        </small>
                                    </div>
                                    <Switch
                                        checked={item.enabled}
                                        label={`Bật/tắt ${item.name}`}
                                        disabled={busy || !item.exists}
                                        onChange={() =>
                                            void ctx.mutate(
                                                "toggle_mod",
                                                {
                                                    id: item.id,
                                                    enabled: !item.enabled,
                                                },
                                                item.enabled
                                                    ? "Đã tắt mod"
                                                    : "Đã bật mod",
                                            )
                                        }
                                    />
                                </div>
                                {!item.exists && (
                                    <Tag kind="red">Thiếu thư mục</Tag>
                                )}
                                <div className="mod-actions">
                                    <IconButton
                                        title="Ghim mod"
                                        icon={Pin}
                                        active={item.pinned}
                                        onClick={() =>
                                            void ctx.mutate("pin_mod", {
                                                id: item.id,
                                                pinned: !item.pinned,
                                            })
                                        }
                                    />
                                    <IconButton
                                        title="Mở thư mục"
                                        icon={FolderOpen}
                                        onClick={() =>
                                            void ctx.run("open_folder", {
                                                path: item.folder,
                                            })
                                        }
                                    />
                                    <span />
                                    <IconButton
                                        title="Chuyển vào thùng rác"
                                        icon={Trash2}
                                        onClick={() => setRemove(item)}
                                    />
                                </div>
                            </div>
                        </article>
                    ))}
                </div>
            ) : (
                <Section>
                    <Empty
                        icon={LayoutGrid}
                        title={
                            data.mods.length
                                ? "Không tìm thấy mod"
                                : "Thư viện chưa có mod"
                        }
                        description={
                            data.mods.length
                                ? "Thử đổi bộ lọc hoặc từ khóa tìm kiếm."
                                : data.configured
                                  ? "Nhập một thư mục hoặc file ZIP để bắt đầu."
                                  : "Mở kho dữ liệu có sẵn hoặc tạo kho trong Cài đặt."
                        }
                        action={
                            <Button
                                icon={Plus}
                                variant="primary"
                                onClick={() =>
                                    data.configured
                                        ? setAdd(true)
                                        : go("settings")
                                }
                            >
                                {" "}
                                {data.configured
                                    ? "Nhập mod"
                                    : "Thiết lập kho dữ liệu"}
                            </Button>
                        }
                    />
                </Section>
            )}
            {add && (
                <ImportDialog
                    ctx={ctx}
                    initial={category === "all" ? "unsorted" : category}
                    entity={entity}
                    onClose={() => setAdd(false)}
                />
            )}
            {newGroup && (
                <Modal title="Tạo nhóm mod" onClose={() => setNewGroup(false)}>
                    <Field label="Tên nhóm">
                        <input
                            value={groupName}
                            onChange={(e) => setGroupName(e.target.value)}
                            placeholder="Tên nhân vật hoặc vũ khí"
                            autoFocus
                        />
                    </Field>
                    <div className="modal-actions">
                        <Button onClick={() => setNewGroup(false)}>Hủy</Button>
                        <Button
                            variant="primary"
                            disabled={!groupName.trim() || busy}
                            onClick={async () => {
                                await ctx.mutate(
                                    "add_entity",
                                    { category, name: groupName },
                                    "Đã tạo nhóm",
                                );
                                setNewGroup(false);
                            }}
                        >
                            Tạo nhóm
                        </Button>
                    </div>
                </Modal>
            )}
            {remove && (
                <Modal
                    title="Chuyển mod vào thùng rác?"
                    onClose={() => setRemove(null)}
                >
                    <p className="muted">
                        {remove.name} sẽ được chuyển vào thùng rác của kho dữ
                        liệu. Bạn có thể khôi phục sau.
                    </p>
                    <div className="modal-actions">
                        <Button onClick={() => setRemove(null)}>Hủy</Button>
                        <Button
                            variant="danger"
                            icon={Trash2}
                            onClick={async () => {
                                await ctx.mutate(
                                    "trash_mod",
                                    { id: remove.id },
                                    "Đã chuyển vào thùng rác",
                                );
                                setRemove(null);
                            }}
                        >
                            Chuyển vào thùng rác
                        </Button>
                    </div>
                </Modal>
            )}
        </div>
    );
}
function ImportDialog({
    ctx,
    initial,
    entity: initialEntity,
    onClose,
}: {
    ctx: AppContext;
    initial: Category;
    entity: string;
    onClose: () => void;
}) {
    const [category, setCategory] = useState<Category>(initial);
    const [entity, setEntity] = useState(initialEntity);
    const [sources, setSources] = useState<string[]>([]);
    async function pick(directory: boolean) {
        try {
            const result = await choose(
                directory,
                directory ? undefined : ["zip"],
                true,
            );
            if (result)
                setSources((old) => [
                    ...new Set([
                        ...old,
                        ...(Array.isArray(result) ? result : [result]),
                    ]),
                ]);
        } catch (e) {
            ctx.notify(String(e), true);
        }
    }
    async function submit() {
        const r = await ctx.run<{
            snapshot: Snapshot;
            imported: string[];
            errors: string[];
        }>("import_mods", { sources, category, entity });
        if (r) {
            ctx.setData(r.snapshot);
            if (r.errors.length) ctx.notify(r.errors.join("\n"), true);
            else ctx.notify(`Đã nhập ${r.imported.length} mod`);
            if (r.imported.length) onClose();
        }
    }
    return (
        <Modal title="Nhập mod" onClose={onClose}>
            <div className="form-grid">
                <Field label="Danh mục">
                    <select
                        value={category}
                        onChange={(e) => {
                            setCategory(e.target.value as Category);
                            setEntity("");
                        }}
                    >
                        {Object.entries(categories).map(([id, label]) => (
                            <option value={id} key={id}>
                                {label}
                            </option>
                        ))}
                    </select>
                </Field>
                {category !== "unsorted" && (
                    <Field label="Nhóm / nhân vật">
                        <input
                            list="existing-entities"
                            value={entity}
                            onChange={(e) => setEntity(e.target.value)}
                            placeholder="Chọn hoặc nhập tên"
                        />
                        <datalist id="existing-entities">
                            {ctx.data.entities[category].map((v) => (
                                <option key={v} value={v} />
                            ))}
                        </datalist>
                    </Field>
                )}
            </div>
            <div className="drop-area">
                <Archive size={32} />
                <strong>Chọn nguồn mod</strong>
                <p>Thư mục hoặc file ZIP</p>
                <div className="inline-actions">
                    <Button icon={FolderOpen} onClick={() => void pick(true)}>
                        Thư mục
                    </Button>
                    <Button icon={Plus} onClick={() => void pick(false)}>
                        File ZIP
                    </Button>
                </div>
            </div>
            {sources.map((source) => (
                <div key={source} className="simple-row">
                    <span className="ellipsis">{source}</span>
                    <IconButton
                        icon={X}
                        title="Bỏ chọn"
                        onClick={() =>
                            setSources((v) => v.filter((s) => s !== source))
                        }
                    />
                </div>
            ))}
            <div className="modal-actions">
                <Button onClick={onClose}>Hủy</Button>
                <Button
                    variant="primary"
                    icon={Download}
                    disabled={
                        !sources.length ||
                        (category !== "unsorted" && !entity.trim()) ||
                        ctx.busy
                    }
                    onClick={() => void submit()}
                >
                    Nhập {sources.length || ""} mod
                </Button>
            </div>
        </Modal>
    );
}

export function CollectionsPage({ ctx }: { ctx: AppContext }) {
    const [creating, setCreating] = useState(false);
    const [name, setName] = useState("");
    const [ids, setIds] = useState<string[]>([]);
    return (
        <div className="page">
            <PageHeader
                title="Bộ sưu tập"
                description="Lưu các nhóm mod để chuyển đổi nhanh theo bộ trang phục hoặc cấu hình."
                actions={
                    <Button
                        variant="primary"
                        icon={Plus}
                        onClick={() => {
                            if (!ctx.data.configured) {
                                ctx.go("settings");
                                return;
                            }
                            setCreating(true);
                            setName("");
                            setIds([]);
                        }}
                    >
                        Tạo bộ sưu tập
                    </Button>
                }
            />
            {ctx.data.collections.length ? (
                <div className="collection-grid">
                    {ctx.data.collections.map((c) => (
                        <Section key={c.id} className="collection-card">
                            <span className="collection-icon">
                                <FolderClosed size={28} />
                            </span>
                            <h2>{c.name}</h2>
                            <p className="muted">{c.mods.length} mod</p>
                            <div className="collection-list">
                                {c.mods.slice(0, 5).map((m, i) => (
                                    <div key={i}>
                                        <Package size={15} />
                                        {m.modName}
                                    </div>
                                ))}
                            </div>
                            <div className="inline-actions">
                                <Button
                                    variant="primary"
                                    icon={Play}
                                    onClick={() =>
                                        void ctx.mutate(
                                            "apply_collection",
                                            { id: c.id, enabled: true },
                                            "Đã áp dụng bộ sưu tập",
                                        )
                                    }
                                >
                                    Áp dụng
                                </Button>
                                <Button
                                    icon={Square}
                                    onClick={() =>
                                        void ctx.mutate(
                                            "apply_collection",
                                            { id: c.id, enabled: false },
                                            "Đã tắt bộ sưu tập",
                                        )
                                    }
                                >
                                    Tắt
                                </Button>
                                <IconButton
                                    icon={Trash2}
                                    title="Xóa bộ sưu tập"
                                    onClick={() => {
                                        if (
                                            window.confirm(
                                                `Xóa bộ sưu tập ${c.name}?`,
                                            )
                                        )
                                            void ctx.mutate(
                                                "remove_collection",
                                                { id: c.id },
                                            );
                                    }}
                                />
                            </div>
                        </Section>
                    ))}
                </div>
            ) : (
                <Section>
                    <Empty
                        icon={FolderClosed}
                        title="Chưa có bộ sưu tập"
                        description="Tạo nhóm từ các mod trong thư viện để bật hoặc tắt đồng thời."
                        action={
                            <Button
                                icon={Plus}
                                variant="primary"
                                onClick={() =>
                                    ctx.data.configured
                                        ? setCreating(true)
                                        : ctx.go("settings")
                                }
                            >
                                Tạo bộ sưu tập
                            </Button>
                        }
                    />
                </Section>
            )}
            {creating && (
                <Modal
                    title="Tạo bộ sưu tập"
                    onClose={() => setCreating(false)}
                >
                    <Field label="Tên bộ sưu tập">
                        <input
                            value={name}
                            onChange={(e) => setName(e.target.value)}
                            placeholder="Ví dụ: Trang phục yêu thích"
                        />
                    </Field>
                    <div className="selection-list">
                        {ctx.data.mods.length ? (
                            ctx.data.mods.map((m) => (
                                <label key={m.id} className="selection-row">
                                    <input
                                        type="checkbox"
                                        checked={ids.includes(m.id)}
                                        onChange={(e) =>
                                            setIds((v) =>
                                                e.target.checked
                                                    ? [...v, m.id]
                                                    : v.filter(
                                                          (id) => id !== m.id,
                                                      ),
                                            )
                                        }
                                    />
                                    <ModThumb
                                        item={m}
                                        className="recent-thumb"
                                    />
                                    <span>
                                        {m.name}
                                        <small>
                                            {m.entity || categories[m.category]}
                                        </small>
                                    </span>
                                </label>
                            ))
                        ) : (
                            <p className="muted">
                                Thêm mod vào thư viện trước.
                            </p>
                        )}
                    </div>
                    <div className="modal-actions">
                        <Button onClick={() => setCreating(false)}>Hủy</Button>
                        <Button
                            variant="primary"
                            disabled={!name.trim() || !ids.length || ctx.busy}
                            onClick={async () => {
                                await ctx.mutate(
                                    "save_collection",
                                    { name, ids },
                                    "Đã tạo bộ sưu tập",
                                );
                                setCreating(false);
                            }}
                        >
                            Lưu ({ids.length})
                        </Button>
                    </div>
                </Modal>
            )}
        </div>
    );
}

export function TrashPage({ ctx }: { ctx: AppContext }) {
    return (
        <div className="page">
            <PageHeader
                title="Thùng rác"
                description="Khôi phục các mod đã được chuyển khỏi thư viện."
            />
            <Section title={`${ctx.data.trash.length} mục`}>
                {ctx.data.trash.length ? (
                    <div className="table-wrap">
                        <table>
                            <thead>
                                <tr>
                                    <th>Tên mod</th>
                                    <th>Danh mục</th>
                                    <th>Ngày xóa</th>
                                    <th />
                                </tr>
                            </thead>
                            <tbody>
                                {ctx.data.trash.map((t) => (
                                    <tr key={t.id}>
                                        <td>
                                            <strong>{t.modName}</strong>
                                            <small>{t.entity}</small>
                                        </td>
                                        <td>
                                            {categories[t.category] ||
                                                t.category}
                                        </td>
                                        <td>{formatDate(t.deletedAt)}</td>
                                        <td>
                                            <Button
                                                icon={RotateCcw}
                                                disabled={ctx.busy}
                                                onClick={() =>
                                                    void ctx.mutate(
                                                        "restore_mod",
                                                        { id: t.id },
                                                        "Đã khôi phục mod",
                                                    )
                                                }
                                            >
                                                Khôi phục
                                            </Button>
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                ) : (
                    <Empty
                        icon={Trash2}
                        title="Thùng rác trống"
                        description="Các mod đã xóa khỏi thư viện sẽ xuất hiện ở đây."
                    />
                )}
            </Section>
        </div>
    );
}

export function FixPage({ ctx }: { ctx: AppContext }) {
    const [scope, setScope] = useState("all");
    const [faceFix, setFaceFix] = useState(false);
    const [issues, setIssues] = useState<Issue[] | null>(null);
    const [selected, setSelected] = useState<string[]>([]);
    const [orfix, setOrfix] = useState<OrFixStatus | null>(null);
    const fixableCount = new Set(issues?.filter((i) => i.fixable).map((i) => i.path)).size;
    const manualCount = issues?.filter((i) => !i.fixable).length || 0;
    useEffect(() => {
        if (!ctx.data.configured) return;
        let alive = true;
        void call<OrFixStatus>("orfix_status")
            .then((st) => {
                if (alive) setOrfix(st);
            })
            .catch(() => {});
        return () => {
            alive = false;
        };
    }, [ctx.data.configured, ctx.data.settings.modsPath]);
    async function scan(nextFaceFix = faceFix) {
        const r = await ctx.run<Issue[]>("scan_mods", {
            category: scope === "all" ? null : scope,
            faceFix: nextFaceFix,
        });
        if (r) {
            setIssues(r);
            setSelected([
                ...new Set(r.filter((i) => i.fixable).map((i) => i.path)),
            ]);
            ctx.notify(`Quét xong, phát hiện ${r.length} vấn đề`);
        }
    }
    async function apply() {
        const result = await ctx.run<{ snapshot: Snapshot; count: number }>(
            "fix_mods",
            { paths: selected, faceFix },
        );
        if (result) {
            ctx.setData(result.snapshot);
            ctx.notify(`Đã sửa ${result.count} tệp`);
            await scan(faceFix);
        }
    }
    async function updateOrfix() {
        const res = await ctx.run<OrFixUpdateResult>("update_orfix");
        if (res) {
            setOrfix(res.status);
            ctx.notify(res.message);
        }
    }
    return (
        <div className="page">
            <PageHeader
                title="Fix Mods"
                description="Sửa lỗi nhân vật ám xanh/vàng (ORFix / NNFix, mod gộp, lệch slot ps-t), TexFx, Face Fix và cập nhật ORFix.ini."
                actions={
                    <div className="inline-actions">
                        <Button
                            icon={RefreshCw}
                            onClick={() => void updateOrfix()}
                            disabled={ctx.busy || !ctx.data.configured}
                        >
                            Cập nhật ORFix.ini
                        </Button>
                        <Button
                            variant="primary"
                            icon={Search}
                            onClick={() => void scan()}
                            disabled={ctx.busy || !ctx.data.configured}
                        >
                            Quét mod
                        </Button>
                    </div>
                }
            />
            {orfix && (
                <div
                    className="inline-actions"
                    style={{
                        flexWrap: "wrap",
                        gap: 8,
                        marginBottom: 12,
                        alignItems: "center",
                    }}
                >
                    <Tag kind={orfix.orfixExists ? "green" : "red"}>
                        {orfix.orfixExists
                            ? `ORFix.ini${orfix.version ? ` v${orfix.version}` : ""}`
                            : "Thiếu ORFix.ini trong thư mục Mods"}
                    </Tag>
                    <Tag kind={orfix.orfixApiExists ? "green" : "amber"}>
                        {orfix.orfixApiExists ? "ORFixAPI.ini sẵn sàng" : "Thiếu ORFixAPI.ini"}
                    </Tag>
                    {orfix.texfxTarget && (
                        <Tag kind="accent">TexFx đã cài</Tag>
                    )}
                    {orfix.duplicates.length > 0 && (
                        <Tag kind="amber">
                            Trùng {orfix.duplicates.length} file ORFix trong thư mục con
                        </Tag>
                    )}
                    {!orfix.orfixExists && orfix.modsPathReady && (
                        <span className="muted">
                            Thiếu ORFix.ini sẽ khiến nhân vật vẫn bị ám xanh dù INI đã sửa — bấm «Cập nhật ORFix.ini» để tải.
                        </span>
                    )}
                </div>
            )}
            <div className="metric-grid">
                <Metric
                    icon={Package}
                    label="Mod trong kho"
                    value={ctx.data.mods.length}
                    onClick={() => ctx.go("library")}
                    tone="blue"
                />
                <Metric
                    icon={CircleAlert}
                    label="Vấn đề phát hiện"
                    value={issues?.length || 0}
                    onClick={() => {}}
                    tone="violet"
                />
                <Metric
                    icon={Wrench}
                    label="Tệp có thể sửa"
                    value={fixableCount}
                    onClick={() => {}}
                    tone="green"
                />
            </div>
            <Section
                title="Kết quả chẩn đoán"
                actions={
                    <div className="inline-actions" style={{ flexWrap: "wrap" }}>
                        <label
                            className="inline-actions"
                            style={{ gap: 6, cursor: "pointer", fontSize: 13 }}
                            title="Bật nếu nhân vật bị mất makeup hoặc xuất hiện vòng trắng trên mặt sau khi dùng ORFix"
                        >
                            <input
                                type="checkbox"
                                checked={faceFix}
                                disabled={ctx.busy}
                                onChange={(e) => {
                                    const next = e.target.checked;
                                    setFaceFix(next);
                                    if (issues !== null) void scan(next);
                                }}
                            />
                            <span>Face Fix</span>
                        </label>
                        <select
                            aria-label="Phạm vi quét"
                            value={scope}
                            onChange={(e) => setScope(e.target.value)}
                        >
                            <option value="all">Tất cả mod</option>
                            {Object.entries(categories).map(([key, label]) => (
                                <option key={key} value={key}>
                                    {label}
                                </option>
                            ))}
                        </select>
                        <Button
                            icon={Wrench}
                            variant="primary"
                            disabled={!selected.length || ctx.busy}
                            onClick={() => void apply()}
                        >
                            Sửa {selected.length || ""} tệp
                        </Button>
                    </div>
                }
            >
                {issues !== null && manualCount > 0 && (
                    <p className="muted" style={{ marginBottom: 12 }}>
                        {manualCount} vấn đề cần kiểm tra thủ công. Launcher tự sửa ORFix / NNFix (gồm mod gộp nhánh if/else, sắp xếp lại slot ps-t lệch gây ám xanh, đổi sai ORFix↔NNFix, TexFx và Face Fix tùy chọn). File DDS/IB thiếu cần khôi phục từ gói mod gốc. INI và thư mục tiền tố DISABLED được bỏ qua.
                    </p>
                )}
                {issues === null ? (
                    <Empty
                        icon={ShieldCheck}
                        title="Sẵn sàng chẩn đoán"
                        description="Chọn phạm vi và quét để xem các lỗi cấu hình thực tế."
                        action={
                            <Button
                                icon={Search}
                                onClick={() => void scan()}
                                disabled={!ctx.data.configured || ctx.busy}
                            >
                                Bắt đầu quét
                            </Button>
                        }
                    />
                ) : issues.length === 0 ? (
                    <Empty
                        icon={CheckCircle2}
                        title="Không phát hiện lỗi"
                        description="Kiểm tra đã hoàn tất."
                    />
                ) : (
                    <div className="table-wrap">
                        <table>
                            <thead>
                                <tr>
                                    <th>Chọn</th>
                                    <th>Mod / Tệp</th>
                                    <th>Vấn đề</th>
                                    <th>Trạng thái</th>
                                </tr>
                            </thead>
                            <tbody>
                                {issues.map((i, n) => (
                                    <tr key={`${i.path}-${n}`}>
                                        <td>
                                            <input
                                                type="checkbox"
                                                disabled={!i.fixable}
                                                checked={
                                                    i.fixable &&
                                                    selected.includes(i.path)
                                                }
                                                onChange={(e) =>
                                                    setSelected((v) =>
                                                        e.target.checked
                                                            ? [...v, i.path]
                                                            : v.filter(
                                                                  (p) =>
                                                                      p !==
                                                                      i.path,
                                                              ),
                                                    )
                                                }
                                            />
                                        </td>
                                        <td>
                                            <strong>{i.modName}</strong>
                                            <small title={i.path}>
                                                {i.path.split(/[\\/]/).pop()}{" "}
                                                {i.line > 0
                                                    ? `· Dòng ${i.line}`
                                                    : ""}
                                            </small>
                                        </td>
                                        <td>{i.message}</td>
                                        <td>
                                            <Tag
                                                kind={
                                                    i.fixable
                                                        ? "accent"
                                                        : i.severity === "error"
                                                          ? "red"
                                                          : "amber"
                                                }
                                            >
                                                {i.fixable
                                                    ? "Có thể sửa"
                                                    : "Cần xử lý thủ công"}
                                            </Tag>
                                            {!i.fixable && (
                                                <IconButton
                                                    icon={FolderOpen}
                                                    title="Mở thư mục chứa tệp cần kiểm tra"
                                                    onClick={() => void ctx.run("open_folder", {
                                                        path: i.path.replace(/[\\/][^\\/]+$/, ""),
                                                    })}
                                                />
                                            )}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                )}
            </Section>
            <Section title="Lịch sử sửa lỗi">
                {ctx.data.history.length ? (
                    <div className="table-wrap">
                        <table>
                            <thead>
                                <tr>
                                    <th>Thao tác</th>
                                    <th>Ngày</th>
                                    <th>Kết quả</th>
                                    <th />
                                </tr>
                            </thead>
                            <tbody>
                                {ctx.data.history.map((h) => (
                                    <tr key={h.id}>
                                        <td>
                                            <strong>{h.scopeLabel}</strong>
                                        </td>
                                        <td>{formatDate(h.timestampUtc)}</td>
                                        <td>{h.resultMessage}</td>
                                        <td>
                                            <Button
                                                icon={RotateCcw}
                                                disabled={
                                                    h.isUndone ||
                                                    !h.rustBackups ||
                                                    ctx.busy
                                                }
                                                onClick={() =>
                                                    void ctx.mutate(
                                                        "undo_fix",
                                                        { id: h.id },
                                                        "Đã hoàn tác",
                                                    )
                                                }
                                            >
                                                {h.isUndone
                                                    ? "Đã hoàn tác"
                                                    : "Hoàn tác"}
                                            </Button>
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                ) : (
                    <Empty icon={Clock} title="Chưa có lịch sử sửa lỗi" />
                )}
            </Section>
        </div>
    );
}

export function SettingsPage({ ctx }: { ctx: AppContext }) {
    const [settings, setSettings] = useState<Settings>({
        ...ctx.data.settings,
        launchDelay: ctx.data.settings.launchDelay || 1500,
    });
    useEffect(
        () =>
            setSettings({
                ...ctx.data.settings,
                launchDelay: ctx.data.settings.launchDelay || 1500,
            }),
        [ctx.data.file, ctx.data.settings],
    );
    const patch = (key: keyof Settings, value: string | number | boolean) =>
        setSettings((old) => ({ ...old, [key]: value }));
    async function existing() {
        try {
            const path = await choose(false, ["json"]);
            if (typeof path === "string")
                await ctx.mutate(
                    "open_database",
                    { path },
                    "Đã mở kho dữ liệu",
                );
        } catch (e) {
            ctx.notify(String(e), true);
        }
    }
    const save = () =>
        void ctx.mutate(
            "save_settings",
            { settings: { ...settings, theme: ctx.dark ? "dark" : "light" } },
            "Đã lưu cài đặt",
        );
    return (
        <div className="page settings-page">
            <PageHeader
                title="Cài đặt"
                description="Thiết lập đường dẫn cài đặt, hành vi và giao diện launcher."
                actions={
                    <Button
                        icon={Check}
                        variant="primary"
                        disabled={ctx.busy || !settings.dataPath}
                        onClick={save}
                    >
                        Lưu cài đặt
                    </Button>
                }
            />
            <Section
                title="Trò chơi và 3DMigoto"
                actions={
                    <div className="inline-actions">
                        <Button
                            icon={Search}
                            disabled={ctx.busy}
                            onClick={async () => {
                                const game = await ctx.run<string>("detect_game");
                                if (game) {
                                    patch("gameExe", game);
                                    ctx.notify("Đã tìm thấy game. Nhấn Lưu cài đặt để áp dụng.");
                                }
                            }}
                        >
                            Tự tìm game
                        </Button>
                        <Button
                            icon={RotateCcw}
                            disabled={ctx.busy}
                            onClick={async () => {
                                const bundled = await ctx.run<Settings>("bundled_loader");
                                if (bundled) {
                                    setSettings((old) => ({
                                        ...old,
                                        loaderExe: bundled.loaderExe,
                                        modsPath: bundled.modsPath,
                                    }));
                                    ctx.notify("Đã kiểm tra 3DMigoto tích hợp. Nhấn Lưu cài đặt để sử dụng.");
                                }
                            }}
                        >
                            Dùng bản tích hợp
                        </Button>
                    </div>
                }
            >
                <div className="form-grid">
                    <PathField
                        label="Genshin Impact (.exe)"
                        value={settings.gameExe}
                        extensions={["exe"]}
                        onChange={(v) => patch("gameExe", v)}
                    />
                    <PathField
                        label="3DMigoto Loader (.exe)"
                        value={settings.loaderExe}
                        extensions={["exe"]}
                        onChange={(v) => patch("loaderExe", v)}
                    />
                </div>
                <PathField
                    label="Thư mục Mods của 3DMigoto"
                    directory
                    value={settings.modsPath}
                    onChange={(v) => patch("modsPath", v)}
                />
                <Field
                    label="Độ trễ khởi chạy"
                    description="Khoảng thời gian chờ sau khi loader sẵn sàng."
                >
                    <div className="input-with-unit">
                        <input
                            type="number"
                            min={1000}
                            max={5000}
                            step={100}
                            value={settings.launchDelay}
                            onChange={(e) =>
                                patch("launchDelay", Number(e.target.value))
                            }
                        />
                        <span>ms</span>
                    </div>
                </Field>
            </Section>
            <Section
                title="Kho dữ liệu"
                actions={
                    <Tag kind={ctx.data.configured ? "green" : "amber"}>
                        {ctx.data.configured ? "Đã kết nối" : "Chưa kết nối"}
                    </Tag>
                }
            >
                <div className="settings-callout">
                    <span className="shortcut-icon">
                        <FolderOpen size={23} />
                    </span>
                    <div>
                        <strong>Mở kho dữ liệu hiện có</strong>
                        <p>
                            Chọn datalauncher.json để sử dụng các mod, cấu hình
                            và bộ sưu tập đã lưu từ launcher trước.
                        </p>
                    </div>
                    <Button icon={FolderOpen} onClick={() => void existing()}>
                        Mở JSON
                    </Button>
                </div>
                <PathField
                    label="Thư mục Data Mods"
                    value={settings.dataPath}
                    directory
                    disabled={ctx.data.configured}
                    onChange={(v) => patch("dataPath", v)}
                />
                {ctx.data.portableRoot && (
                    <div className="setting-row">
                        <div>
                            <strong>Thư mục launcher</strong>
                            <small>{ctx.data.portableRoot}</small>
                        </div>
                        <Button icon={FolderOpen} onClick={() =>
                            void ctx.run("open_folder", { path: ctx.data.portableRoot })
                        }>
                            Mở thư mục
                        </Button>
                    </div>
                )}
            </Section>
            <Section title="Giao diện">
                <div className="setting-row">
                    <div>
                        <strong>Chủ đề</strong>
                        <small>
                            Chọn màu nền phù hợp với không gian làm việc.
                        </small>
                    </div>
                    <div className="theme-options">
                        <button
                            className={ctx.dark ? "selected" : ""}
                            onClick={() => !ctx.dark && ctx.setTheme()}
                        >
                            <span className="theme-preview dark-preview" />
                            Tối
                        </button>
                        <button
                            className={!ctx.dark ? "selected" : ""}
                            onClick={() => ctx.dark && ctx.setTheme()}
                        >
                            <span className="theme-preview light-preview" />
                            Sáng
                        </button>
                    </div>
                </div>
                <PathField
                    label="Ảnh bìa màn hình tổng quan"
                    value={settings.heroImage}
                    extensions={["jpg", "jpeg", "png", "webp"]}
                    onChange={(v) => patch("heroImage", v)}
                />
                <div className="inline-actions">
                    <Button
                        variant="ghost"
                        icon={RotateCcw}
                        onClick={() => patch("heroImage", "")}
                    >
                        Ảnh mặc định
                    </Button>
                </div>
            </Section>
            <div className="settings-footer">
                <span className="muted">
                    Thay đổi đường dẫn có hiệu lực sau khi lưu.
                </span>
                <Button
                    variant="primary"
                    icon={Check}
                    disabled={ctx.busy || !settings.dataPath}
                    onClick={save}
                >
                    Lưu cài đặt
                </Button>
            </div>
        </div>
    );
}
