import { useEffect, useState, type ReactNode } from "react";
import { invoke } from "@tauri-apps/api/core";
import { open } from "@tauri-apps/plugin-dialog";
import {
    ArrowUpRight,
    Check,
    ChevronRight,
    CircleAlert,
    FolderOpen,
    ImageIcon,
    X,
    type LucideIcon,
} from "lucide-react";
import type { ModItem } from "./types";

export const call = <T,>(command: string, args: Record<string, unknown> = {}) =>
    invoke<T>(command, args);
export async function choose(
    directory = false,
    extensions?: string[],
    multiple = false,
) {
    return open({
        directory,
        multiple,
        filters: extensions ? [{ name: "Tệp hỗ trợ", extensions }] : undefined,
    });
}
export function PageHeader({
    title,
    description,
    actions,
}: {
    title: string;
    description?: string;
    actions?: ReactNode;
}) {
    return (
        <header className="page-heading">
            <div>
                <h1>{title}</h1>
                {description && <p>{description}</p>}
            </div>
            {actions && <div className="page-actions">{actions}</div>}
        </header>
    );
}
export function Button({
    children,
    onClick,
    icon: Icon,
    variant = "secondary",
    disabled = false,
    title,
    type = "button",
}: {
    children?: ReactNode;
    onClick?: () => void;
    icon?: LucideIcon;
    variant?: "primary" | "secondary" | "danger" | "ghost";
    disabled?: boolean;
    title?: string;
    type?: "button" | "submit";
}) {
    return (
        <button
            type={type}
            className={`button ${variant}`}
            onClick={onClick}
            disabled={disabled}
            title={title}
        >
            {Icon && <Icon size={17} />} {children}
        </button>
    );
}
export function IconButton({
    icon: Icon,
    title,
    onClick,
    active = false,
}: {
    icon: LucideIcon;
    title: string;
    onClick: () => void;
    active?: boolean;
}) {
    return (
        <button
            className={`icon-button ${active ? "active" : ""}`}
            title={title}
            aria-label={title}
            onClick={onClick}
        >
            <Icon size={17} />
        </button>
    );
}
export function Section({
    title,
    actions,
    children,
    className = "",
}: {
    title?: string;
    actions?: ReactNode;
    children: ReactNode;
    className?: string;
}) {
    return (
        <section className={`panel ${className}`}>
            {title && (
                <div className="panel-heading">
                    <h2>{title}</h2>
                    {actions}
                </div>
            )}
            {children}
        </section>
    );
}
export function Empty({
    icon: Icon,
    title,
    description,
    action,
}: {
    icon: LucideIcon;
    title: string;
    description?: string;
    action?: ReactNode;
}) {
    return (
        <div className="empty">
            <span className="empty-icon">
                <Icon size={25} />
            </span>
            <h3>{title}</h3>
            {description && <p>{description}</p>}
            {action}
        </div>
    );
}
export function Tag({
    children,
    kind = "neutral",
}: {
    children: ReactNode;
    kind?: "neutral" | "green" | "amber" | "red" | "accent";
}) {
    return <span className={`tag ${kind}`}>{children}</span>;
}
export function Switch({
    checked,
    onChange,
    label,
    disabled = false,
}: {
    checked: boolean;
    onChange: () => void;
    label: string;
    disabled?: boolean;
}) {
    return (
        <button
            className={`switch ${checked ? "on" : ""}`}
            role="switch"
            aria-checked={checked}
            aria-label={label}
            onClick={onChange}
            disabled={disabled}
        >
            <span />
        </button>
    );
}
export function Field({
    label,
    description,
    children,
}: {
    label: string;
    description?: string;
    children: ReactNode;
}) {
    return (
        <div className="field">
            <label>{label}</label>
            {description && <small>{description}</small>}
            {children}
        </div>
    );
}
export function PathField({
    label,
    value,
    onChange,
    directory = false,
    extensions,
    disabled = false,
}: {
    label: string;
    value: string;
    onChange: (value: string) => void;
    directory?: boolean;
    extensions?: string[];
    disabled?: boolean;
}) {
    return (
        <Field label={label}>
            <div className="path-field">
                <input
                    value={value}
                    placeholder="Chưa chọn đường dẫn"
                    onChange={(e) => onChange(e.target.value)}
                    disabled={disabled}
                />
                <Button
                    icon={FolderOpen}
                    disabled={disabled}
                    onClick={async () => {
                        const result = await choose(directory, extensions);
                        if (typeof result === "string") onChange(result);
                    }}
                >
                    Chọn
                </Button>
            </div>
        </Field>
    );
}
export function Modal({
    title,
    children,
    onClose,
    wide = false,
}: {
    title: string;
    children: ReactNode;
    onClose: () => void;
    wide?: boolean;
}) {
    useEffect(() => {
        const close = (event: KeyboardEvent) => {
            if (event.key === "Escape") onClose();
        };
        document.addEventListener("keydown", close);
        return () => document.removeEventListener("keydown", close);
    }, [onClose]);
    return (
        <div
            className="modal-backdrop"
            onMouseDown={(e) => {
                if (e.target === e.currentTarget) onClose();
            }}
        >
            <div
                className={`modal ${wide ? "wide" : ""}`}
                role="dialog"
                aria-modal="true"
                aria-label={title}
            >
                <div className="modal-heading">
                    <h2>{title}</h2>
                    <IconButton icon={X} title="Đóng" onClick={onClose} />
                </div>
                {children}
            </div>
        </div>
    );
}
export function LocalImage({
    path,
    className = "",
    fallback,
}: {
    path: string;
    className?: string;
    fallback?: string;
}) {
    const [url, setUrl] = useState("");
    useEffect(() => {
        let active = true;
        setUrl("");
        if (path)
            call<string>("image_data", { path })
                .then((v) => {
                    if (active) setUrl(v);
                })
                .catch(() => {});
        return () => {
            active = false;
        };
    }, [path]);
    return url || fallback ? (
        <img
            className={className}
            src={url || fallback}
            alt=""
            loading="lazy"
        />
    ) : (
        <div className={`image-placeholder ${className}`}>
            <ImageIcon size={26} />
        </div>
    );
}
export function ModThumb({
    item,
    className = "",
}: {
    item: ModItem;
    className?: string;
}) {
    return <LocalImage className={className} path={item.thumb || item.icon} />;
}
export function Shortcut({
    icon: Icon,
    title,
    description,
    onClick,
    external = false,
}: {
    icon: LucideIcon;
    title: string;
    description: string;
    onClick: () => void;
    external?: boolean;
}) {
    return (
        <button className="shortcut" onClick={onClick}>
            <span className="shortcut-icon">
                <Icon size={20} />
            </span>
            <span>
                <strong>{title}</strong>
                <small>{description}</small>
            </span>
            {external ? <ArrowUpRight size={16} /> : <ChevronRight size={16} />}
        </button>
    );
}
export function Toast({
    message,
    error,
    onClose,
}: {
    message: string;
    error: boolean;
    onClose: () => void;
}) {
    return (
        <div className={`toast ${error ? "error" : ""}`} role="status">
            {error ? <CircleAlert size={20} /> : <Check size={20} />}
            <span>{message}</span>
            <IconButton icon={X} title="Đóng thông báo" onClick={onClose} />
        </div>
    );
}
