// ─── Toast ──────────────────────────────────────────────────────────────────
export type ToastType = "success" | "error" | "info";

export type ToastItem = {
	id: number;
	msg: string;
	type: ToastType;
};

// ─── App shell ───────────────────────────────────────────────────────────────
export type ViewKey =
	| "login"
	| "dashboard"
	| "repository"
	| "sops"
	| "sop-editor"
	| "workflow"
	| "audit"
	| "search"
	| "settings"
	| "onboarding"
	| "versions";

// ─── Button ──────────────────────────────────────────────────────────────────
export type ButtonVariant =
	| "primary"
	| "outline"
	| "ghost"
	| "danger"
	| "success"
	| "amber";

// ─── Badge keys ──────────────────────────────────────────────────────────────
export type StatusKey = "draft" | "under_revision" | "published" | "archived";
export type PriorityKey = "Urgente" | "Haute" | "Normale";
export type RoleKey = "Admin" | "Éditeur" | "Lecteur";

// ─── Workflow item ────────────────────────────────────────────────────────────
export type WfItem = {
	id: number;
	doc: string;
	av: string;
	author: string;
	submitted: string;
	ver: string;
	ref?: string;
	priority: PriorityKey;
	days: number;
	status: string;
};

// ─── Common callbacks ─────────────────────────────────────────────────────────
export type OnClose = () => void;
export type SetView = (v: ViewKey) => void;
