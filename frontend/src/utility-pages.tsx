import { useState, useEffect } from "react";
import {
    Activity,
    ArrowUpRight,
    Bot,
    Calculator,
    Check,
    CircleAlert,
    Clock,
    CloudDownload,
    Cpu,
    Database,
    Download,
    ExternalLink,
    FolderOpen,
    Gamepad2,
    Globe,
    Keyboard,
    Layers,
    Library,
    Monitor,
    Package,
    Play,
    Plus,
    Puzzle,
    RefreshCw,
    Search,
    ShieldCheck,
    Sparkles,
    Square,
    Trash2,
    UserRound,
    X,
} from "lucide-react";
import type { AppContext } from "./main";
import type { Macro, MacroStep, Snapshot } from "./types";
import {
    Button,
    Empty,
    Field,
    IconButton,
    Modal,
    PageHeader,
    PathField,
    Section,
    Shortcut,
    Switch,
    Tag,
    choose,
    call,
} from "./ui";

const newMacro = (): Macro => ({
    id: "",
    name: "",
    enabled: true,
    steps: [],
    triggerKeys: [],
    repeatCount: 1,
    stopMode: 2,
    restrictToGame: true,
    jitterMinMs: 0,
    jitterMaxMs: 0,
});
const stepNames = [
    "Nhấn phím",
    "Thả phím",
    "Di chuyển chuột",
    "Nhấn chuột",
    "Thả chuột",
    "Cuộn chuột",
];
const nameKey = (vk: number) =>
    vk >= 65 && vk <= 90
        ? String.fromCharCode(vk)
        : vk === 32
          ? "Space"
          : vk === 13
            ? "Enter"
            : vk === 16
              ? "Shift"
              : vk === 17
                ? "Ctrl"
                : vk === 18
                  ? "Alt"
                  : `VK ${vk}`;

export function MacroPage({ ctx }: { ctx: AppContext }) {
    const [pro, setPro] = useState(false);
    const [editing, setEditing] = useState<Macro | null>(null);
    const [record, setRecord] = useState(false);
    const list = pro ? ctx.data.macroPros : ctx.data.macros;
    useEffect(() => {
        if (!record) return;
        let last = performance.now();
        const listener = (event: KeyboardEvent) => {
            if (event.repeat) return;
            event.preventDefault();
            if (event.key === "Escape") {
                setRecord(false);
                return;
            }
            const now = performance.now();
            const step: MacroStep = {
                kind: event.type === "keydown" ? 0 : 1,
                vk: event.keyCode,
                delayMs: Math.round(now - last),
            };
            last = now;
            setEditing((old) =>
                old ? { ...old, steps: [...old.steps, step] } : old,
            );
        };
        window.addEventListener("keydown", listener, true);
        window.addEventListener("keyup", listener, true);
        return () => {
            window.removeEventListener("keydown", listener, true);
            window.removeEventListener("keyup", listener, true);
        };
    }, [record]);
    function addStep() {
        setEditing((old) =>
            old
                ? {
                      ...old,
                      steps: [...old.steps, { kind: 0, vk: 69, delayMs: 100 }],
                  }
                : old,
        );
    }
    function editStep(i: number, patch: Partial<MacroStep>) {
        setEditing((old) =>
            old
                ? {
                      ...old,
                      steps: old.steps.map((s, n) =>
                          n === i ? { ...s, ...patch } : s,
                      ),
                  }
                : old,
        );
    }
    async function play(m: Macro) {
        ctx.notify(
            "Macro sẽ bắt đầu sau 3 giây. Chuyển sang game; nhấn Pause để dừng.",
        );
        try {
            await call("play_macro", { id: m.id, pro });
            ctx.notify("Macro đã dừng");
        } catch (e) {
            ctx.notify(String(e), true);
        }
    }
    return (
        <div className="page">
            <PageHeader
                title="Macro"
                description="Tạo và phát lại chuỗi thao tác bàn phím, chuột."
                actions={
                    <>
                        <Button
                            icon={Square}
                            disabled={!ctx.status.macroRunning}
                            onClick={() =>
                                void ctx.run(
                                    "cancel_macro",
                                    {},
                                    "Đang dừng macro",
                                )
                            }
                        >
                            Dừng
                        </Button>
                        <Button
                            variant="primary"
                            icon={Plus}
                            onClick={() =>
                                ctx.data.configured
                                    ? setEditing(newMacro())
                                    : ctx.go("settings")
                            }
                        >
                            Tạo macro
                        </Button>
                    </>
                }
            />
            <div className="tab-strip">
                <button
                    className={!pro ? "selected" : ""}
                    onClick={() => setPro(false)}
                >
                    Macro cơ bản <span>{ctx.data.macros.length}</span>
                </button>
                <button
                    className={pro ? "selected" : ""}
                    onClick={() => setPro(true)}
                >
                    Macro Pro <span>{ctx.data.macroPros.length}</span>
                </button>
            </div>
            <Section
                title="Chuỗi thao tác"
                actions={
                    <Tag kind={ctx.status.macroRunning ? "green" : "neutral"}>
                        {ctx.status.macroRunning ? "Đang phát" : "Sẵn sàng"}
                    </Tag>
                }
            >
                {list.length ? (
                    <div className="table-wrap">
                        <table>
                            <thead>
                                <tr>
                                    <th>Tên</th>
                                    <th>Thao tác</th>
                                    <th>Lặp</th>
                                    <th>Hành động</th>
                                </tr>
                            </thead>
                            <tbody>
                                {list.map((m) => (
                                    <tr key={m.id}>
                                        <td>
                                            <strong>{m.name}</strong>
                                            <small>
                                                {m.restrictToGame
                                                    ? "Chỉ trong game"
                                                    : "Mọi cửa sổ"}
                                            </small>
                                        </td>
                                        <td>{m.steps?.length || 0}</td>
                                        <td>{m.repeatCount || 1}</td>
                                        <td>
                                            <div className="inline-actions">
                                                <Button
                                                    icon={Play}
                                                    variant="primary"
                                                    disabled={
                                                        ctx.status.macroRunning
                                                    }
                                                    onClick={() => void play(m)}
                                                >
                                                    Phát
                                                </Button>
                                                <Button
                                                    onClick={() =>
                                                        setEditing(
                                                            structuredClone(m),
                                                        )
                                                    }
                                                >
                                                    Sửa
                                                </Button>
                                                <IconButton
                                                    icon={Trash2}
                                                    title="Xóa macro"
                                                    onClick={() => {
                                                        if (
                                                            window.confirm(
                                                                `Xóa ${m.name}?`,
                                                            )
                                                        )
                                                            void ctx.mutate(
                                                                "remove_macro",
                                                                {
                                                                    id: m.id,
                                                                    pro,
                                                                },
                                                            );
                                                    }}
                                                />
                                            </div>
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                ) : (
                    <Empty
                        icon={Keyboard}
                        title="Chưa có macro"
                        description="Ghi phím hoặc tạo từng thao tác để lưu chuỗi macro."
                        action={
                            <Button
                                icon={Plus}
                                onClick={() =>
                                    ctx.data.configured
                                        ? setEditing(newMacro())
                                        : ctx.go("settings")
                                }
                            >
                                Tạo macro
                            </Button>
                        }
                    />
                )}
            </Section>
            <Section title="Điều khiển">
                <div className="setting-row">
                    <div>
                        <strong>Dừng khẩn cấp</strong>
                        <small>
                            Nhấn Pause hoặc Ctrl + Alt + Shift + F12 khi đang phát để dừng và nhả toàn bộ phím/chuột.
                        </small>
                    </div>
                    <div className="inline-actions">
                        <kbd>Pause</kbd>
                        <kbd>Ctrl+Alt+Shift+F12</kbd>
                    </div>
                </div>
            </Section>
            {editing && (
                <Modal
                    title={editing.id ? "Chỉnh sửa macro" : "Tạo macro"}
                    wide
                    onClose={() => {
                        setRecord(false);
                        setEditing(null);
                    }}
                >
                    <div className="form-grid">
                        <Field label="Tên macro">
                            <input
                                value={editing.name}
                                onChange={(e) =>
                                    setEditing({
                                        ...editing,
                                        name: e.target.value,
                                    })
                                }
                                placeholder="Tên chuỗi thao tác"
                            />
                        </Field>
                        <Field label="Số lần lặp">
                            <input
                                type="number"
                                min={1}
                                max={1000}
                                value={editing.repeatCount}
                                onChange={(e) =>
                                    setEditing({
                                        ...editing,
                                        repeatCount: Number(e.target.value),
                                        stopMode: 2,
                                    })
                                }
                            />
                        </Field>
                    </div>
                    <div className="form-grid">
                        <Field label="Jitter tối thiểu (ms)">
                            <input
                                type="number"
                                min={0}
                                max={5000}
                                value={editing.jitterMinMs || 0}
                                onChange={(e) =>
                                    setEditing({
                                        ...editing,
                                        jitterMinMs: Number(e.target.value) || 0,
                                    })
                                }
                            />
                        </Field>
                        <Field label="Jitter tối đa (ms)">
                            <input
                                type="number"
                                min={0}
                                max={5000}
                                value={editing.jitterMaxMs || 0}
                                onChange={(e) =>
                                    setEditing({
                                        ...editing,
                                        jitterMaxMs: Number(e.target.value) || 0,
                                    })
                                }
                            />
                        </Field>
                    </div>
                    <div className="setting-row">
                        <div>
                            <strong>Chỉ chạy trong game</strong>
                        </div>
                        <Switch
                            label="Chỉ chạy trong game"
                            checked={editing.restrictToGame}
                            onChange={() =>
                                setEditing({
                                    ...editing,
                                    restrictToGame: !editing.restrictToGame,
                                })
                            }
                        />
                    </div>
                    <div className="panel-heading">
                        <h3>Thao tác ({editing.steps.length})</h3>
                        <div className="inline-actions">
                            <Button
                                variant={record ? "danger" : "secondary"}
                                icon={record ? Square : Keyboard}
                                onClick={() => setRecord((v) => !v)}
                            >
                                {record ? "Dừng ghi (Esc)" : "Ghi phím"}
                            </Button>
                            <Button icon={Plus} onClick={addStep}>
                                Thêm bước
                            </Button>
                        </div>
                    </div>
                    <div className="macro-steps">
                        {editing.steps.map((s, i) => (
                            <div className="macro-step" key={i}>
                                <span>{i + 1}</span>
                                <select
                                    value={s.kind}
                                    onChange={(e) =>
                                        editStep(i, {
                                            kind: Number(e.target.value),
                                        })
                                    }
                                >
                                    {stepNames
                                        .slice(0, pro ? 6 : 2)
                                        .map((name, n) => (
                                            <option value={n} key={n}>
                                                {name}
                                            </option>
                                        ))}
                                </select>
                                {s.kind < 2 ? (
                                    <input
                                        aria-label="Mã phím"
                                        value={nameKey(s.vk)}
                                        readOnly
                                        onKeyDown={(e) => {
                                            e.preventDefault();
                                            editStep(i, { vk: e.keyCode });
                                        }}
                                        title="Bấm vào ô và nhấn phím"
                                    />
                                ) : s.kind === 2 ? (
                                    <>
                                        <input
                                            type="number"
                                            aria-label="DX"
                                            value={s.dx || 0}
                                            onChange={(e) =>
                                                editStep(i, {
                                                    dx: Number(e.target.value),
                                                })
                                            }
                                        />
                                        <input
                                            type="number"
                                            aria-label="DY"
                                            value={s.dy || 0}
                                            onChange={(e) =>
                                                editStep(i, {
                                                    dy: Number(e.target.value),
                                                })
                                            }
                                        />
                                    </>
                                ) : s.kind === 5 ? (
                                    <input
                                        type="number"
                                        aria-label="Cuộn"
                                        value={s.wheel || 0}
                                        onChange={(e) =>
                                            editStep(i, {
                                                wheel: Number(e.target.value),
                                            })
                                        }
                                    />
                                ) : (
                                    <select
                                        value={s.button || 0}
                                        onChange={(e) =>
                                            editStep(i, {
                                                button: Number(e.target.value),
                                            })
                                        }
                                    >
                                        <option value={0}>Trái</option>
                                        <option value={1}>Phải</option>
                                        <option value={2}>Giữa</option>
                                        <option value={3}>X1</option>
                                        <option value={4}>X2</option>
                                    </select>
                                )}
                                <div className="input-with-unit">
                                    <input
                                        type="number"
                                        min={0}
                                        value={s.delayMs}
                                        onChange={(e) =>
                                            editStep(i, {
                                                delayMs: Number(e.target.value),
                                            })
                                        }
                                    />
                                    <span>ms</span>
                                </div>
                                <IconButton
                                    icon={X}
                                    title="Xóa bước"
                                    onClick={() =>
                                        setEditing({
                                            ...editing,
                                            steps: editing.steps.filter(
                                                (_, n) => n !== i,
                                            ),
                                        })
                                    }
                                />
                            </div>
                        ))}
                    </div>
                    <div className="modal-actions">
                        <Button
                            onClick={() => {
                                setRecord(false);
                                setEditing(null);
                            }}
                        >
                            Hủy
                        </Button>
                        <Button
                            variant="primary"
                            icon={Check}
                            disabled={
                                !editing.name.trim() ||
                                !editing.steps.length ||
                                record
                            }
                            onClick={async () => {
                                await ctx.mutate(
                                    "save_macro",
                                    { data: editing, pro },
                                    "Đã lưu macro",
                                );
                                setEditing(null);
                            }}
                        >
                            Lưu macro
                        </Button>
                    </div>
                </Modal>
            )}
        </div>
    );
}

export function StarLuxePage({ ctx }: { ctx: AppContext }) {
    const [directory, setDirectory] = useState(ctx.data.settings.starluxeDir || "");
    const [ini, setIni] = useState(ctx.data.settings.starluxeIni || "");
    const [presets, setPresets] = useState<string[]>([]);
    const [selected, setSelected] = useState("");
    useEffect(() => {
        setDirectory(ctx.data.settings.starluxeDir || "");
        setIni(ctx.data.settings.starluxeIni || "");
    }, [ctx.data.settings.starluxeDir, ctx.data.settings.starluxeIni]);
    async function scan() {
        const result = await ctx.run<string[]>("list_presets", {
            path: directory,
        });
        if (result) {
            setPresets(result);
            setSelected("");
        }
    }
    return (
        <div className="page">
            <PageHeader
                title="StarLuxe"
                description="Quản lý thư viện preset ReShade dành cho Genshin Impact."
                actions={
                    <Button
                        icon={ExternalLink}
                        onClick={() =>
                            void ctx.run("open_service", {
                                service: "starluxe",
                            })
                        }
                    >
                        Tài nguyên StarLuxe
                    </Button>
                }
            />
            <section className="feature-banner starluxe-banner">
                <div>
                    <span className="feature-icon">
                        <Sparkles size={28} />
                    </span>
                    <h2>ReShade presets</h2>
                    <p>
                        Chọn bộ hiệu ứng yêu thích và áp dụng vào cấu hình
                        ReShade của game.
                    </p>
                </div>
                <Sparkles className="feature-art" size={150} />
            </section>
            <Section title="Thiết lập preset">
                <PathField
                    label="Thư mục chứa preset"
                    directory
                    value={directory}
                    onChange={(v) => {
                        setDirectory(v);
                        void ctx.savePrefs({ starluxeDir: v });
                    }}
                />
                <PathField
                    label="Tệp ReShade.ini của game"
                    value={ini}
                    extensions={["ini"]}
                    onChange={(v) => {
                        setIni(v);
                        void ctx.savePrefs({ starluxeIni: v });
                    }}
                />
                <div className="inline-actions">
                    <Button
                        icon={Search}
                        disabled={!directory || ctx.busy}
                        onClick={() => void scan()}
                    >
                        Quét preset
                    </Button>
                    <Button
                        variant="primary"
                        icon={Check}
                        disabled={!ini || !selected || ctx.busy}
                        onClick={() =>
                            void ctx.run(
                                "apply_preset",
                                { ini, preset: selected },
                                "Đã áp dụng preset",
                            )
                        }
                    >
                        Áp dụng preset
                    </Button>
                </div>
            </Section>
            <Section title={`Preset (${presets.length})`}>
                {presets.length ? (
                    <div className="selection-list">
                        {presets.map((path) => (
                            <label className="selection-row" key={path}>
                                <input
                                    type="radio"
                                    name="preset"
                                    checked={selected === path}
                                    onChange={() => setSelected(path)}
                                />
                                <span>
                                    <strong>{path.split(/[\\/]/).pop()}</strong>
                                    <small>{path}</small>
                                </span>
                            </label>
                        ))}
                    </div>
                ) : (
                    <Empty
                        icon={Sparkles}
                        title="Chưa tìm thấy preset"
                        description="Chọn thư mục StarLuxe hoặc ReShade rồi quét."
                    />
                )}
            </Section>
        </div>
    );
}

export function HoYoLabPage({ ctx }: { ctx: AppContext }) {
    const [adding, setAdding] = useState(false);
    const [accountName, setAccountName] = useState("");
    const [cookie, setCookie] = useState("");
    return (
        <div className="page">
            <PageHeader
                title="HoYoLAB"
                description="Quản lý tài khoản và các hoạt động HoYoLAB."
                actions={
                    <Button
                        icon={ExternalLink}
                        onClick={() =>
                            void ctx.run("open_service", { service: "hoyolab" })
                        }
                    >
                        Mở HoYoLAB
                    </Button>
                }
            />
            <Section
                title="Tài khoản"
                actions={
                    <div className="inline-actions">
                        {ctx.data.accounts.length > 0 && (
                            <Button
                                icon={Check}
                                disabled={ctx.busy}
                                onClick={async () => {
                                    const result = await ctx.run<{
                                        snapshot: Snapshot;
                                        message: string;
                                        success: boolean;
                                    }>("hoyolab_checkin_all");
                                    if (result) {
                                        ctx.setData(result.snapshot);
                                        ctx.notify(
                                            result.message,
                                            !result.success,
                                        );
                                    }
                                }}
                            >
                                Điểm danh tất cả
                            </Button>
                        )}
                        <Button
                            icon={Plus}
                            variant="primary"
                            onClick={() =>
                                ctx.data.configured
                                    ? setAdding(true)
                                    : ctx.go("settings")
                            }
                        >
                            Thêm tài khoản
                        </Button>
                    </div>
                }
            >
                {ctx.data.accounts.length ? (
                    ctx.data.accounts.map((a) => (
                        <div className="account-row" key={a.id}>
                            <span className="shortcut-icon">
                                <UserRound size={21} />
                            </span>
                            <div>
                                <strong>{a.name}</strong>
                                <small>
                                    {a.lastResult || "HoYoLAB"}
                                    {a.resin !== undefined && a.maxResin
                                        ? ` · Nhựa ${a.resin}/${a.maxResin}`
                                        : ""}
                                </small>
                            </div>
                            <div className="inline-actions">
                                {a.lastResult && (
                                    <Tag kind={a.lastSuccess ? "green" : "amber"}>
                                        {a.lastSuccess ? "Đã điểm danh" : "Cần kiểm tra"}
                                    </Tag>
                                )}
                                <Button
                                    icon={Check}
                                    disabled={ctx.busy}
                                    onClick={async () => {
                                        const result = await ctx.run<{
                                            snapshot: Snapshot;
                                            message: string;
                                            success: boolean;
                                        }>("hoyolab_checkin", { id: a.id });
                                        if (result) {
                                            ctx.setData(result.snapshot);
                                            ctx.notify(
                                                result.message,
                                                !result.success,
                                            );
                                        }
                                    }}
                                >
                                    Điểm danh
                                </Button>
                                <IconButton
                                    icon={Trash2}
                                    title="Xóa tài khoản"
                                    onClick={() => {
                                        if (window.confirm(`Xóa tài khoản ${a.name}?`))
                                            void ctx.mutate(
                                                "hoyolab_remove",
                                                { id: a.id },
                                                "Đã xóa tài khoản",
                                            );
                                    }}
                                />
                            </div>
                        </div>
                    ))
                ) : (
                    <Empty
                        icon={UserRound}
                        title="Chưa liên kết tài khoản"
                        description="Thêm tài khoản HoYoLAB hiện có để điểm danh trực tiếp."
                        action={
                            <Button
                                icon={Plus}
                                onClick={() =>
                                    ctx.data.configured
                                        ? setAdding(true)
                                        : ctx.go("settings")
                                }
                            >
                                Thêm tài khoản
                            </Button>
                        }
                    />
                )}
            </Section>
            <Section title="Tiện ích HoYoLAB">
                <div className="shortcut-grid">
                    <Shortcut
                        icon={Check}
                        title="Trang điểm danh"
                        description="Nhận phần thưởng hằng ngày"
                        external
                        onClick={() =>
                            void ctx.run("open_service", { service: "checkin" })
                        }
                    />
                    <Shortcut
                        icon={Package}
                        title="Đổi mã quà tặng"
                        description="Trang đổi mã chính thức"
                        external
                        onClick={() =>
                            void ctx.run("open_service", { service: "redeem" })
                        }
                    />
                    <Shortcut
                        icon={Calculator}
                        title="Bồi dưỡng"
                        description="Tính toán nguyên liệu"
                        onClick={() => ctx.go("calculator")}
                    />
                </div>
            </Section>
            {adding && (
                <Modal
                    title="Thêm tài khoản HoYoLAB"
                    onClose={() => {
                        setCookie("");
                        setAdding(false);
                    }}
                >
                    <Field label="Tên tài khoản">
                        <input
                            value={accountName}
                            onChange={(e) => setAccountName(e.target.value)}
                            placeholder="Tài khoản chính"
                        />
                    </Field>
                    <Field
                        label="Cookie HoYoLAB"
                        description="Cookie được lưu vào kho dữ liệu trên máy và gửi đến API HoYoLAB khi điểm danh."
                    >
                        <textarea
                            rows={5}
                            value={cookie}
                            onChange={(e) => setCookie(e.target.value)}
                            placeholder="ltuid_v2=...; ltoken_v2=..."
                        />
                    </Field>
                    <div className="modal-actions">
                        <Button
                            onClick={() => {
                                setCookie("");
                                setAdding(false);
                            }}
                        >
                            Hủy
                        </Button>
                        <Button
                            variant="primary"
                            disabled={
                                !accountName.trim() ||
                                !cookie.trim() ||
                                ctx.busy
                            }
                            onClick={async () => {
                                const r = await ctx.run<Snapshot>(
                                    "hoyolab_add",
                                    { name: accountName, cookie },
                                );
                                if (r) {
                                    ctx.setData(r);
                                    setCookie("");
                                    setAdding(false);
                                    ctx.notify("Đã thêm tài khoản");
                                }
                            }}
                        >
                            Lưu tài khoản
                        </Button>
                    </div>
                </Modal>
            )}
        </div>
    );
}

export function ResourcePage({
    ctx,
    calculator,
}: {
    ctx: AppContext;
    calculator: boolean;
}) {
    return (
        <div className="page">
            <PageHeader
                title={calculator ? "Dự tính bồi dưỡng" : "Cơ sở dữ liệu"}
                description={
                    calculator
                        ? "Lên kế hoạch nâng cấp nhân vật và vũ khí."
                        : "Tra cứu thông tin nhân vật, vũ khí, nguyên liệu và lịch farm."
                }
            />
            <section className="feature-banner resource-banner">
                <div>
                    <span className="feature-icon">
                        {calculator ? (
                            <Calculator size={28} />
                        ) : (
                            <Database size={28} />
                        )}
                    </span>
                    <h2>
                        {calculator
                            ? "HoYoLAB Calculator"
                            : "Genshin resources"}
                    </h2>
                    <p>
                        {calculator
                            ? "Sử dụng công cụ tính nguyên liệu chính thức để lên kế hoạch."
                            : "Mở cơ sở dữ liệu cộng đồng để tra cứu thông tin trò chơi."}
                    </p>
                    <Button
                        variant="primary"
                        icon={ArrowUpRight}
                        onClick={() =>
                            void ctx.run("open_service", {
                                service: calculator ? "calculator" : "database",
                            })
                        }
                    >
                        {calculator ? "Mở công cụ tính" : "Mở cơ sở dữ liệu"}
                    </Button>
                </div>
                {calculator ? (
                    <Calculator className="feature-art" size={142} />
                ) : (
                    <Library className="feature-art" size={150} />
                )}
            </section>
            <Section title="Liên kết hữu ích">
                <div className="shortcut-grid">
                    <Shortcut
                        icon={Globe}
                        title="HoYoLAB"
                        description="Cộng đồng và hướng dẫn"
                        external
                        onClick={() =>
                            void ctx.run("open_service", { service: "hoyolab" })
                        }
                    />
                    <Shortcut
                        icon={Database}
                        title="Paimon.moe"
                        description="Thông tin và lịch farm"
                        external
                        onClick={() =>
                            void ctx.run("open_service", {
                                service: "database",
                            })
                        }
                    />
                    <Shortcut
                        icon={Package}
                        title="GameBanana"
                        description="Khám phá mod"
                        external
                        onClick={() =>
                            void ctx.run("open_service", {
                                service: "gamebanana",
                            })
                        }
                    />
                </div>
            </Section>
        </div>
    );
}

export function Live2DPage({ ctx }: { ctx: AppContext }) {
    const [exe, setExe] = useState(
        ctx.data.settings.petExe || localStorage.getItem("hoyo-pet-exe") || "",
    );
    const [model, setModel] = useState(
        ctx.data.settings.petModel ||
            localStorage.getItem("hoyo-pet-model") ||
            "",
    );
    const [scale, setScale] = useState(ctx.data.settings.petScale || 1);
    const [clickThrough, setClickThrough] = useState(
        !!ctx.data.settings.petClickThrough,
    );
    useEffect(() => {
        if (ctx.data.settings.petExe) setExe(ctx.data.settings.petExe);
        if (ctx.data.settings.petModel) setModel(ctx.data.settings.petModel);
        if (ctx.data.settings.petScale) setScale(ctx.data.settings.petScale);
        setClickThrough(!!ctx.data.settings.petClickThrough);
    }, [
        ctx.data.settings.petExe,
        ctx.data.settings.petModel,
        ctx.data.settings.petScale,
        ctx.data.settings.petClickThrough,
    ]);
    return (
        <div className="page">
            <PageHeader
                title="Live2D"
                description="Điều khiển desktop pet và model Cubism."
            />
            <section className="feature-banner pet-banner">
                <div>
                    <span className="feature-icon">
                        <Bot size={26} />
                    </span>
                    <h2>Desktop companion</h2>
                    <p>
                        Khởi chạy pet Live2D và điều chỉnh hiển thị trực tiếp
                        trên desktop.
                    </p>
                </div>
                <Bot size={132} className="feature-art" />
            </section>
            <Section title="Runtime Live2D">
                <PathField
                    label="AlyaPet.exe"
                    extensions={["exe"]}
                    value={exe}
                    onChange={(v) => {
                        setExe(v);
                        localStorage.setItem("hoyo-pet-exe", v);
                        void ctx.savePrefs({ petExe: v });
                    }}
                />
                <PathField
                    label="Model Cubism (.model3.json)"
                    extensions={["json"]}
                    value={model}
                    onChange={(v) => {
                        setModel(v);
                        localStorage.setItem("hoyo-pet-model", v);
                        void ctx.savePrefs({ petModel: v });
                    }}
                />
                <div className="inline-actions">
                    <Button
                        variant="primary"
                        icon={Play}
                        disabled={!exe}
                        onClick={() =>
                            void ctx.run(
                                "pet_start",
                                { exe, model },
                                "Đã khởi chạy pet",
                            )
                        }
                    >
                        Khởi chạy
                    </Button>
                    <Button
                        icon={Square}
                        onClick={() =>
                            void ctx.run(
                                "pet_control",
                                { command: "quit" },
                                "Đã gửi lệnh tắt pet",
                            )
                        }
                    >
                        Tắt pet
                    </Button>
                    <Button
                        onClick={() =>
                            void ctx.run("pet_control", { command: "show" })
                        }
                    >
                        Hiện
                    </Button>
                    <Button
                        onClick={() =>
                            void ctx.run("pet_control", { command: "hide" })
                        }
                    >
                        Ẩn
                    </Button>
                </div>
            </Section>
            <Section title="Hiển thị">
                <div className="setting-row">
                    <div>
                        <strong>Thu phóng</strong>
                        <small>{Math.round(scale * 100)}%</small>
                    </div>
                    <input
                        type="range"
                        min={0.25}
                        max={2}
                        step={0.05}
                        value={scale}
                        onChange={(e) => setScale(Number(e.target.value))}
                        onPointerUp={() => {
                            void ctx.savePrefs({ petScale: scale });
                            void ctx.run("pet_control", {
                                command: `scale ${scale}`,
                            });
                        }}
                    />
                </div>
                <div className="setting-row">
                    <div>
                        <strong>Xuyên chuột</strong>
                        <small>Cho phép nhấp vào ứng dụng phía sau pet.</small>
                    </div>
                    <Switch
                        label="Xuyên chuột"
                        checked={clickThrough}
                        onChange={() => {
                            const next = !clickThrough;
                            setClickThrough(next);
                            void ctx.savePrefs({ petClickThrough: next });
                            void ctx.run("pet_control", {
                                command: `clickthrough ${next ? "on" : "off"}`,
                            });
                        }}
                    />
                </div>
            </Section>
        </div>
    );
}

export function PluginsPage({ ctx }: { ctx: AppContext }) {
    const [interval, setIntervalValue] = useState(
        ctx.data.settings.storyInterval || 250,
    );
    const [threshold, setThreshold] = useState(
        ctx.data.settings.storyThreshold || 0.86,
    );
    const [first, setFirst] = useState(ctx.data.settings.storyFirst ?? true);
    useEffect(() => {
        setIntervalValue(ctx.data.settings.storyInterval || 250);
        setThreshold(ctx.data.settings.storyThreshold || 0.86);
        setFirst(ctx.data.settings.storyFirst ?? true);
    }, [
        ctx.data.settings.storyInterval,
        ctx.data.settings.storyThreshold,
        ctx.data.settings.storyFirst,
    ]);
    const [url, setUrl] = useState("");
    const [result, setResult] = useState<{
        name: string;
        version: string;
        updated: number;
        files: { name: string; size: number }[];
    } | null>(null);
    return (
        <div className="page">
            <PageHeader
                title="Plugin"
                description="Các tiện ích mở rộng và tích hợp của launcher."
            />
            <div className="plugin-grid">
                <Section className="plugin-card">
                    <span className="shortcut-icon">
                        <Package size={25} />
                    </span>
                    <h2>GameBanana</h2>
                    <Tag kind="green">Tra cứu mod</Tag>
                    <p className="muted">
                        Kiểm tra phiên bản và danh sách file mod từ GameBanana.
                    </p>
                    <Button
                        icon={ExternalLink}
                        onClick={() =>
                            void ctx.run("open_service", {
                                service: "gamebanana",
                            })
                        }
                    >
                        Khám phá mod
                    </Button>
                </Section>
                <Section className="plugin-card">
                    <span className="shortcut-icon">
                        <Bot size={25} />
                    </span>
                    <h2>Live2D overlay</h2>
                    <Tag kind="accent">Runtime riêng</Tag>
                    <p className="muted">
                        Điều khiển pet Live2D thông qua tiến trình AlyaPet.
                    </p>
                    <Button onClick={() => ctx.go("live2d")}>Cấu hình</Button>
                </Section>
                <Section className="plugin-card">
                    <span className="shortcut-icon">
                        <Gamepad2 size={25} />
                    </span>
                    <h2>Auto Skip Story V2</h2>
                    <Tag kind={ctx.status.storyRunning ? "green" : "accent"}>
                        {ctx.status.storyRunning ? "Đang chạy" : "Rust"}
                    </Tag>
                    <p className="muted">
                        Nhận diện thanh hội thoại, đáp án và chấm bỏ qua trên
                        cửa sổ game.
                    </p>
                    <Button
                        icon={ctx.status.storyRunning ? Square : Play}
                        variant="primary"
                        onClick={async () => {
                            try {
                                if (ctx.status.storyRunning) {
                                    await call("story_stop");
                                    ctx.notify("Đang dừng Auto Skip");
                                } else {
                                    ctx.notify(
                                        "Auto Skip đang chờ cửa sổ game. Pause để dừng.",
                                    );
                                    await call("story_start", {
                                        interval,
                                        threshold,
                                        first,
                                    });
                                    ctx.notify("Auto Skip đã dừng");
                                }
                            } catch (e) {
                                ctx.notify(String(e), true);
                            }
                        }}
                    >
                        {ctx.status.storyRunning ? "Dừng" : "Bắt đầu"}
                    </Button>
                </Section>
            </div>
            <Section
                title="Auto Skip Story"
                actions={
                    <Tag kind={ctx.status.storyRunning ? "green" : "neutral"}>
                        {ctx.status.storyClicks} lần bấm
                    </Tag>
                }
            >
                <div className="form-grid">
                    <Field label="Chu kỳ nhận diện (ms)">
                        <input
                            type="number"
                            min={100}
                            max={2000}
                            value={interval}
                            onChange={(e) => {
                                const v = Number(e.target.value) || 250;
                                setIntervalValue(v);
                                void ctx.savePrefs({ storyInterval: v });
                            }}
                        />
                    </Field>
                    <Field label="Ngưỡng khớp ảnh">
                        <input
                            type="number"
                            min={0.82}
                            max={0.95}
                            step={0.01}
                            value={threshold}
                            onChange={(e) => {
                                const v = Number(e.target.value) || 0.86;
                                setThreshold(v);
                                void ctx.savePrefs({ storyThreshold: v });
                            }}
                        />
                    </Field>
                </div>
                <div className="setting-row">
                    <div>
                        <strong>Ưu tiên đáp án đầu</strong>
                        <small>
                            Hoạt động khi cửa sổ game đang ở foreground. Nhấn
                            Pause để dừng.
                        </small>
                    </div>
                    <Switch
                        label="Ưu tiên đáp án đầu"
                        checked={first}
                        onChange={() => {
                            const next = !first;
                            setFirst(next);
                            void ctx.savePrefs({ storyFirst: next });
                        }}
                    />
                </div>
            </Section>
            <Section title="Tra cứu mod GameBanana">
                <Field label="Link mod">
                    <div className="path-field">
                        <input
                            placeholder="https://gamebanana.com/mods/…"
                            value={url}
                            onChange={(e) => setUrl(e.target.value)}
                        />
                        <Button
                            variant="primary"
                            icon={Search}
                            disabled={!url.trim() || ctx.busy}
                            onClick={async () => {
                                const r = await ctx.run<
                                    NonNullable<typeof result>
                                >("gamebanana_info", { url });
                                if (r) setResult(r);
                            }}
                        >
                            Kiểm tra
                        </Button>
                    </div>
                </Field>
                {result && (
                    <div className="lookup-result">
                        <h3>{result.name || "Mod GameBanana"}</h3>
                        <Tag>{result.version || "Chưa cung cấp phiên bản"}</Tag>
                        <div className="table-wrap">
                            <table>
                                <thead>
                                    <tr>
                                        <th>Tệp</th>
                                        <th>Dung lượng</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {result.files.map((f, i) => (
                                        <tr key={i}>
                                            <td>{f.name}</td>
                                            <td>
                                                {(f.size / 1024 / 1024).toFixed(
                                                    1,
                                                )}{" "}
                                                MB
                                            </td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </div>
                )}
            </Section>
        </div>
    );
}

export function SystemPage({ ctx }: { ctx: AppContext }) {
    const [release, setRelease] = useState<{
        version: string;
        name: string;
        publishedAt: string;
    } | null>(null);
    const memory = ctx.status.memory;
    return (
        <div className="page">
            <PageHeader
                title="Thông tin hệ thống"
                description="Theo dõi môi trường chạy và thông tin phiên bản ứng dụng."
                actions={
                    <Button
                        icon={RefreshCw}
                        onClick={async () => {
                            const r = await ctx.run<Snapshot>("snapshot");
                            if (r) ctx.setData(r);
                        }}
                    >
                        Làm mới
                    </Button>
                }
            />
            <div className="system-grid">
                <Section title="Ứng dụng">
                    <div className="info-row">
                        <span>Phiên bản</span>
                        <strong>3.0.0</strong>
                    </div>
                    <div className="info-row">
                        <span>Backend</span>
                        <strong>Rust</strong>
                    </div>
                    <div className="info-row">
                        <span>Giao diện</span>
                        <strong>Tauri · React</strong>
                    </div>
                    <div className="info-row">
                        <span>Nền tảng</span>
                        <strong>Windows x64</strong>
                    </div>
                </Section>
                <Section title="Bộ nhớ hệ thống">
                    <div className="memory-display">
                        <strong>{memory.load}%</strong>
                        <span>Đang sử dụng</span>
                    </div>
                    <div className="progress-track">
                        <div style={{ width: `${memory.load}%` }} />
                    </div>
                    <div className="info-row">
                        <span>Khả dụng</span>
                        <strong>
                            {(memory.available / 1024 ** 3).toFixed(1)} GB
                        </strong>
                    </div>
                    <div className="info-row">
                        <span>Tổng RAM</span>
                        <strong>
                            {(memory.total / 1024 ** 3).toFixed(1)} GB
                        </strong>
                    </div>
                </Section>
            </div>
            <Section title="Cập nhật launcher">
                <div className="settings-callout">
                    <span className="shortcut-icon">
                        <CloudDownload size={25} />
                    </span>
                    <div>
                        <strong>Kiểm tra bản phát hành GitHub</strong>
                        <p>
                            {release
                                ? `${release.name || release.version} · ${release.version}`
                                : "Kiểm tra thông tin bản phát hành của dự án."}
                        </p>
                    </div>
                    <Button
                        icon={RefreshCw}
                        variant="primary"
                        disabled={ctx.busy}
                        onClick={async () => {
                            const r =
                                await ctx.run<NonNullable<typeof release>>(
                                    "check_update",
                                );
                            if (r) setRelease(r);
                        }}
                    >
                        Kiểm tra cập nhật
                    </Button>
                </div>
                <Button
                    icon={ExternalLink}
                    onClick={() =>
                        void ctx.run("open_service", { service: "releases" })
                    }
                >
                    Mở Releases
                </Button>
            </Section>
            <Section title="Thư mục">
                <div className="setting-row">
                    <div>
                        <strong>Kho dữ liệu</strong>
                        <small>
                            {ctx.data.settings.dataPath || "Chưa cấu hình"}
                        </small>
                    </div>
                    <Button
                        icon={FolderOpen}
                        disabled={!ctx.data.settings.dataPath}
                        onClick={() =>
                            void ctx.run("open_folder", {
                                path: ctx.data.settings.dataPath,
                            })
                        }
                    >
                        Mở
                    </Button>
                </div>
                <div className="setting-row">
                    <div>
                        <strong>Mods 3DMigoto</strong>
                        <small>
                            {ctx.data.settings.modsPath || "Chưa cấu hình"}
                        </small>
                    </div>
                    <Button
                        icon={FolderOpen}
                        disabled={!ctx.data.settings.modsPath}
                        onClick={() =>
                            void ctx.run("open_folder", {
                                path: ctx.data.settings.modsPath,
                            })
                        }
                    >
                        Mở
                    </Button>
                </div>
            </Section>
        </div>
    );
}
