# Screen Layout

The screen layout gives the multiple information about the current connected user, the page the user is visiting and the options that the system offer. It also shows the navigation and permit to the user to move between pages and the main functions given by the system (like the language switcher, the dark/light theme switcher etc...). It consists of 3 main parts:

- The top bar
- The side bar
- The footer

The layout appears after the login, so the user session must have the user preference when it comes to language and dark or light.

Since there'll also be guided tour, we'll have to know if the user is connected for the first time so we can show the guided tour automatically. For the other times, the user will have to click the button in the top bar to review the guided tour

## The top bar

The top bar contains information about the current page, the actions to change language and theme.

The UI component should be something like:

```tsx
import { useEffect } from "react";
import type { ReactNode } from "react";
import {
 LayoutDashboard,
 FolderOpen,
 FileText,
 ClipboardList,
 Activity,
 Search,
 BookOpen,
 Settings,
} from "lucide-react";
import Avatar from "../common/Avatar";
import RoleBadge from "../common/RoleBadge";
import { ME } from "../../constants/data";
import type { ViewKey, SetView, OnClose } from "../../types";
import type { Translation } from "../../i18n/translations";

type NavItem = {
 k: ViewKey;
 label: string;
 icon: ReactNode;
 badge?: number;
};

type SidebarProps = {
 view: ViewKey;
 setView: SetView;
 t: Translation;
 wfCount: number;
 open: boolean;
 onClose: OnClose;
};

export default function Sidebar({
 view,
 setView,
 t,
 wfCount,
 open,
 onClose,
}: SidebarProps) {
 const main: NavItem[] = [
  {
   k: "dashboard",
   label: t.nav.dashboard,
   icon: <LayoutDashboard size={16} />,
  },
  { k: "repository", label: t.nav.repo, icon: <FolderOpen size={16} /> },
  { k: "sops", label: t.nav.sops, icon: <FileText size={16} /> },
  {
   k: "workflow",
   label: t.nav.workflow,
   icon: <ClipboardList size={16} />,
   badge: wfCount,
  },
  { k: "audit", label: t.nav.audit, icon: <Activity size={16} /> },
  { k: "search", label: t.nav.search, icon: <Search size={16} /> },
 ];
 const sec: NavItem[] = [
  { k: "onboarding", label: t.nav.onboarding, icon: <BookOpen size={16} /> },
  { k: "settings", label: t.nav.settings, icon: <Settings size={16} /> },
 ];

 const isActive = (k: ViewKey): boolean =>
  view === k ||
  (view === "sop-editor" && k === "sops") ||
  (view === "versions" && k === "sops");

 useEffect(() => {
  if (!open) return;
  const close = (e: KeyboardEvent) => {
   if (e.key === "Escape") onClose();
  };
  document.addEventListener("keydown", close);
  return () => document.removeEventListener("keydown", close);
 }, [open, onClose]);

 return (
  <>
   {open && (
    <div
     className="fixed inset-0 bg-black/50 z-30 md:hidden"
     onClick={onClose}
     aria-hidden="true"
    />
   )}
   <div
    className={[
     "w-54.5 shrink-0 bg-sidebar border-r border-sb-border flex flex-col",
     "h-full fixed inset-y-0 left-0 z-40 transition-transform duration-200",
     "md:static",
     open ? "translate-x-0" : "-translate-x-full md:translate-x-0",
    ].join(" ")}
   >
    {/* Logo */}
    <div className="px-4 py-4.5 pb-3.5 border-b border-sb-border">
     <div className="flex items-center gap-2.5">
      <div className="w-8.5 h-8.5 rounded-[10px] shrink-0 bg-linear-to-br from-[#1D4ED8] to-[#7C3AED] flex items-center justify-center">
       <span className="text-white text-sm font-black">S</span>
      </div>
      <div className="flex-1">
       <div className="font-black text-sm text-text-col tracking-tight leading-none">
        SGC
       </div>
       <div className="font-bold text-xs text-subtle tracking-widest mt-0.5">
        BY KONBITEK
       </div>
      </div>
      <button
       onClick={onClose}
       aria-label="Fermer le menu"
       className="md:hidden w-7 h-7 rounded-lg flex items-center justify-center text-muted hover:bg-surf2"
      >
       ✕
      </button>
     </div>
    </div>

    {/* Nav */}
    <nav role="navigation" className="flex-1 px-2 py-2.5 overflow-y-auto">
     {main.map(item => {
      const active = isActive(item.k);
      return (
       <button
        key={item.k}
        onClick={() => {
         setView(item.k);
         onClose();
        }}
        aria-current={active ? "page" : undefined}
        className={[
         "flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm text-left",
         active
          ? "bg-sb-active text-sb-active-text font-bold"
          : "bg-transparent text-muted font-medium hover:bg-surf2",
        ].join(" ")}
       >
        <span className="shrink-0">{item.icon}</span>
        <span className="flex-1 truncate">{item.label}</span>
        {(item.badge ?? 0) > 0 && (
         <span className="bg-amber text-white text-xs font-extrabold px-1.5 py-px rounded-xl">
          {item.badge}
         </span>
        )}
       </button>
      );
     })}

     <div className="h-px bg-sb-border mx-1 my-2" />

     {sec.map(item => {
      const active = isActive(item.k);
      return (
       <button
        key={item.k}
        onClick={() => setView(item.k)}
        aria-current={active ? "page" : undefined}
        className={[
         "flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm text-left",
         active
          ? "bg-sb-active text-sb-active-text font-bold"
          : "bg-transparent text-subtle font-medium hover:bg-surf2",
        ].join(" ")}
       >
        <span className="shrink-0">{item.icon}</span>
        <span className="flex-1 truncate">{item.label}</span>
       </button>
      );
     })}
    </nav>

    {/* Current user */}
    <div className="p-3 border-t border-sb-border">
     <div className="flex items-center gap-2">
      <Avatar av={ME.av} sz={30} />
      <div className="flex-1 min-w-0">
       <div className="text-xs font-bold text-text-col overflow-hidden text-ellipsis whitespace-nowrap leading-none">
        {ME.name.split(" ").slice(0, 2).join(" ")}
       </div>
       <div className="mt-0.5">
        <RoleBadge role={ME.role as import("../../types").RoleKey} />
       </div>
      </div>
     </div>
    </div>
   </div>
  </>
 );
}
```

## The side bar

The side bar will be a menu with all the necessary navigation. The information about the user comes from the session.

The UI component should be something like:

```tsx
import { useEffect } from "react";
import type { ReactNode } from "react";
import {
 LayoutDashboard,
 FolderOpen,
 FileText,
 ClipboardList,
 Activity,
 Search,
 BookOpen,
 Settings,
} from "lucide-react";
import Avatar from "../common/Avatar";
import RoleBadge from "../common/RoleBadge";
import { ME } from "../../constants/data";
import type { ViewKey, SetView, OnClose } from "../../types";
import type { Translation } from "../../i18n/translations";

type NavItem = {
 k: ViewKey;
 label: string;
 icon: ReactNode;
 badge?: number;
};

type SidebarProps = {
 view: ViewKey;
 setView: SetView;
 t: Translation;
 wfCount: number;
 open: boolean;
 onClose: OnClose;
};

export default function Sidebar({
 view,
 setView,
 t,
 wfCount,
 open,
 onClose,
}: SidebarProps) {
 const main: NavItem[] = [
  {
   k: "dashboard",
   label: t.nav.dashboard,
   icon: <LayoutDashboard size={16} />,
  },
  { k: "repository", label: t.nav.repo, icon: <FolderOpen size={16} /> },
  { k: "sops", label: t.nav.sops, icon: <FileText size={16} /> },
  {
   k: "workflow",
   label: t.nav.workflow,
   icon: <ClipboardList size={16} />,
   badge: wfCount,
  },
  { k: "audit", label: t.nav.audit, icon: <Activity size={16} /> },
  { k: "search", label: t.nav.search, icon: <Search size={16} /> },
 ];
 const sec: NavItem[] = [
  { k: "onboarding", label: t.nav.onboarding, icon: <BookOpen size={16} /> },
  { k: "settings", label: t.nav.settings, icon: <Settings size={16} /> },
 ];

 const isActive = (k: ViewKey): boolean =>
  view === k ||
  (view === "sop-editor" && k === "sops") ||
  (view === "versions" && k === "sops");

 useEffect(() => {
  if (!open) return;
  const close = (e: KeyboardEvent) => {
   if (e.key === "Escape") onClose();
  };
  document.addEventListener("keydown", close);
  return () => document.removeEventListener("keydown", close);
 }, [open, onClose]);

 return (
  <>
   {open && (
    <div
     className="fixed inset-0 bg-black/50 z-30 md:hidden"
     onClick={onClose}
     aria-hidden="true"
    />
   )}
   <div
    className={[
     "w-54.5 shrink-0 bg-sidebar border-r border-sb-border flex flex-col",
     "h-full fixed inset-y-0 left-0 z-40 transition-transform duration-200",
     "md:static",
     open ? "translate-x-0" : "-translate-x-full md:translate-x-0",
    ].join(" ")}
   >
    {/* Logo */}
    <div className="px-4 py-4.5 pb-3.5 border-b border-sb-border">
     <div className="flex items-center gap-2.5">
      <div className="w-8.5 h-8.5 rounded-[10px] shrink-0 bg-linear-to-br from-[#1D4ED8] to-[#7C3AED] flex items-center justify-center">
       <span className="text-white text-sm font-black">S</span>
      </div>
      <div className="flex-1">
       <div className="font-black text-sm text-text-col tracking-tight leading-none">
        SGC
       </div>
       <div className="font-bold text-xs text-subtle tracking-widest mt-0.5">
        BY KONBITEK
       </div>
      </div>
      <button
       onClick={onClose}
       aria-label="Fermer le menu"
       className="md:hidden w-7 h-7 rounded-lg flex items-center justify-center text-muted hover:bg-surf2"
      >
       ✕
      </button>
     </div>
    </div>

    {/* Nav */}
    <nav role="navigation" className="flex-1 px-2 py-2.5 overflow-y-auto">
     {main.map(item => {
      const active = isActive(item.k);
      return (
       <button
        key={item.k}
        onClick={() => {
         setView(item.k);
         onClose();
        }}
        aria-current={active ? "page" : undefined}
        className={[
         "flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm text-left",
         active
          ? "bg-sb-active text-sb-active-text font-bold"
          : "bg-transparent text-muted font-medium hover:bg-surf2",
        ].join(" ")}
       >
        <span className="shrink-0">{item.icon}</span>
        <span className="flex-1 truncate">{item.label}</span>
        {(item.badge ?? 0) > 0 && (
         <span className="bg-amber text-white text-xs font-extrabold px-1.5 py-px rounded-xl">
          {item.badge}
         </span>
        )}
       </button>
      );
     })}

     <div className="h-px bg-sb-border mx-1 my-2" />

     {sec.map(item => {
      const active = isActive(item.k);
      return (
       <button
        key={item.k}
        onClick={() => setView(item.k)}
        aria-current={active ? "page" : undefined}
        className={[
         "flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm text-left",
         active
          ? "bg-sb-active text-sb-active-text font-bold"
          : "bg-transparent text-subtle font-medium hover:bg-surf2",
        ].join(" ")}
       >
        <span className="shrink-0">{item.icon}</span>
        <span className="flex-1 truncate">{item.label}</span>
       </button>
      );
     })}
    </nav>

    {/* Current user */}
    <div className="p-3 border-t border-sb-border">
     <div className="flex items-center gap-2">
      <Avatar av={ME.av} sz={30} />
      <div className="flex-1 min-w-0">
       <div className="text-xs font-bold text-text-col overflow-hidden text-ellipsis whitespace-nowrap leading-none">
        {ME.name.split(" ").slice(0, 2).join(" ")}
       </div>
       <div className="mt-0.5">
        <RoleBadge role={ME.role as import("../../types").RoleKey} />
       </div>
      </div>
     </div>
    </div>
   </div>
  </>
 );
}
```

## The footer

Just to write the usual stuff:

```tsx
export default function Footer() {
  const currentYear = new Date().getFullYear();
 return (
  <div className="h-8.5 shrink-0 border-t border-sb-border flex items-center justify-center bg-sidebar">
   <span className="text-xs text-subtle">
    Développé par <strong className="text-muted font-bold">Konbitek</strong>
    {` · © ${currentYear} · Tous droits réservés`}
   </span>
  </div>
 );
}

```
