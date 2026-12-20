export type Category = "characters" | "weapons" | "effects" | "unsorted";
export type Page =
    | "home"
    | "library"
    | Category
    | "collections"
    | "fix"
    | "macro"
    | "starluxe"
    | "hoyolab"
    | "database"
    | "calculator"
    | "live2d"
    | "plugins"
    | "settings"
    | "trash"
    | "system";
export interface Settings {
    gameExe: string;
    loaderExe: string;
    modsPath: string;
    dataPath: string;
    theme: string;
    launchDelay: number;
    gameResolution: string;
    gameDisplayMode: "default" | "windowed" | "fullscreen" | "borderless";
    heroImage: string;
    backgroundImage: string;
    backgroundOpacity: number;
    libraryLayout: "list" | "grid";
    sidebarCollapsed: boolean;
    faceFix: boolean;
    starluxeDir: string;
    starluxeIni: string;
    storyInterval: number;
    storyThreshold: number;
    storyFirst: boolean;
    petExe: string;
    petModel: string;
    petScale: number;
    petClickThrough: boolean;
    minimizeToTray: boolean;
    closeToTray: boolean;
}
export interface ModItem {
    id: string;
    name: string;
    folder: string;
    icon: string;
    thumb: string;
    enabled: boolean;
    pinned: boolean;
    category: Category;
    entity: string;
    exists: boolean;
}
export interface Collection {
    id: string;
    name: string;
    color: string;
    mods: { category: string; entity: string; modName: string }[];
}
export interface TrashItem {
    id: string;
    modName: string;
    category: Category;
    entity: string;
    originalFolder: string;
    trashFolder: string;
    deletedAt: number;
}
export interface HistoryItem {
    id: string;
    scopeLabel: string;
    timestampUtc: number;
    issueCount: number;
    resultMessage: string;
    isUndone: boolean;
    rustBackups?: unknown[];
}
export interface MacroStep {
    kind: number;
    vk: number;
    delayMs: number;
    dx?: number;
    dy?: number;
    button?: number;
    wheel?: number;
}
export interface Macro {
    id: string;
    name: string;
    enabled: boolean;
    steps: MacroStep[];
    triggerKeys: number[];
    repeatCount: number;
    stopMode: number;
    restrictToGame: boolean;
    jitterMinMs: number;
    jitterMaxMs: number;
}
export interface Snapshot {
    gameReady: boolean;
    loaderReady: boolean;
    portableRoot: string;
    startupWarning: string | null;
    file: string | null;
    configured: boolean;
    settings: Settings;
    mods: ModItem[];
    entities: Record<Exclude<Category, "unsorted">, string[]>;
    collections: Collection[];
    trash: TrashItem[];
    recent: { id: string; name: string; enabled: boolean; ts: number }[];
    history: HistoryItem[];
    macros: Macro[];
    macroPros: Macro[];
    enabledPlugins: string[];
    accounts: {
        name: string;
        id: number;
        lastResult?: string;
        lastSuccess?: boolean;
        resin?: number;
        maxResin?: number;
    }[];
}
export interface Status {
    running: boolean;
    loaderRunning: boolean;
    legacyLauncherRunning?: boolean;
    launching: boolean;
    macroRunning: boolean;
    storyRunning: boolean;
    storyClicks: number;
    memory: { total: number; available: number; load: number };
}
export interface Issue {
    path: string;
    modName: string;
    line: number;
    severity: string;
    message: string;
    fixable: boolean;
}
export interface OrFixStatus {
    modsPathReady: boolean;
    orfixExists: boolean;
    orfixApiExists: boolean;
    version: string | null;
    duplicates: string[];
    texfxTarget: string | null;
}
export interface OrFixUpdateResult {
    updated: boolean;
    message: string;
    status: OrFixStatus;
}
export interface GiFixIssue {
    path: string;
    modName: string;
    versions: string[];
    message: string;
    replacements: number;
    blendFiles: number;
    fixable: boolean;
}
export const categories: Record<Category, string> = {
    characters: "Nhân vật",
    weapons: "Vũ khí",
    effects: "Hiệu ứng",
    unsorted: "Chưa phân loại",
};
export const blankSettings: Settings = {
    gameExe: "",
    loaderExe: "",
    modsPath: "",
    dataPath: "",
    theme: "dark",
    launchDelay: 1500,
    gameResolution: "",
    gameDisplayMode: "default",
    heroImage: "",
    backgroundImage: "",
    backgroundOpacity: 0.82,
    libraryLayout: "list",
    sidebarCollapsed: false,
    faceFix: false,
    starluxeDir: "",
    starluxeIni: "",
    storyInterval: 250,
    storyThreshold: 0.86,
    storyFirst: true,
    petExe: "",
    petModel: "",
    petScale: 1,
    petClickThrough: false,
    minimizeToTray: false,
    closeToTray: false,
};
export const blankSnapshot: Snapshot = {
    gameReady: false,
    loaderReady: false,
    portableRoot: "",
    startupWarning: null,
    file: null,
    configured: false,
    settings: blankSettings,
    mods: [],
    entities: { characters: [], weapons: [], effects: [] },
    collections: [],
    trash: [],
    recent: [],
    history: [],
    macros: [],
    macroPros: [],
    enabledPlugins: [],
    accounts: [],
};
export const blankStatus: Status = {
    running: false,
    loaderRunning: false,
    launching: false,
    macroRunning: false,
    storyRunning: false,
    storyClicks: 0,
    memory: { total: 0, available: 0, load: 0 },
};
