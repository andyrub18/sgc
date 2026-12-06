# SOP Index

This section got the list of the SOPs and actions to be taken on them with the possibility to add a new SOP that will be up for validation. There'll be filters about the state of the document:

- All (Fr: Tous, Ht: Tout)
- Drafts (Fr: Brouillons, Ht: Bouyon)
- Under revision (Fr: En révision, Ht: Nan revizyon)
- Published (Fr: Publiés, Ht: Pibliye)
- Archived (Fr: Archivés, Ht: Nan achiv)

Then we'll have a table that will have the necessary columns with a the actions:

- View
- Edit
- Version history

For the table, we'll use Tanstack/react-table and we'll use backend pagination, filtering and sorting for maximum performance.

The UI will be someting like that:

```tsx
import { useState, useMemo } from "react";
import { Plus, Eye, Edit, History, Archive, FileText } from "lucide-react";
import StatusBadge from "../components/common/StatusBadge";
import Button from "../components/common/Button";
import Card from "../components/common/Card";
import { DOCS } from "../constants/data";
import type { SetView, StatusKey } from "../types";
import type { Translation } from "../i18n/translations";

const TABS = ["all", "Brouillon", "En révision", "Publié", "Archivé"];
const TAB_LABELS: Record<string, string> = {
 all: "Tous",
 Brouillon: "Brouillons",
 "En révision": "En révision",
 Publié: "Publiés",
 Archivé: "Archivés",
};

export default function SopList({
 setView,
 t,
}: {
 setView: SetView;
 t: Translation;
}) {
 const [tab, setTab] = useState("all");

 const filtered = useMemo(
  () => (tab === "all" ? DOCS : DOCS.filter(d => d.status === tab)),
  [tab],
 );

 return (
  <div className="p-5 flex flex-col gap-4 overflow-y-auto">
   <div className="flex flex-wrap justify-between items-center gap-2">
    <div className="flex gap-0.5 bg-surf2 rounded-[10px] p-0.5 border border-border-col">
     {TABS.map(t_ => (
      <button
       key={t_}
       onClick={() => setTab(t_)}
       className={[
        "px-3 py-1 rounded-lg text-xs font-bold border-none cursor-pointer",
        tab === t_
         ? "bg-accent text-white"
         : "bg-transparent text-muted",
       ].join(" ")}
      >
       {TAB_LABELS[t_]}
      </button>
     ))}
    </div>
    <Button icon={<Plus size={13} />} onClick={() => setView("sop-editor")}>
     {t.c.newSop}
    </Button>
   </div>

   <Card className="overflow-x-auto">
    <div className="min-w-145">
     <div
      className="grid px-4 py-2 gap-2 text-xs font-extrabold text-subtle tracking-wider border-b border-border-col"
      style={{ gridTemplateColumns: "2fr 90px 80px 130px 110px 100px" }}
     >
      <span>{t.cols.title}</span>
      <span>{t.cols.type}</span>
      <span>VER.</span>
      <span>MISE À JOUR</span>
      <span>{t.cols.status}</span>
      <span>{t.cols.actions}</span>
     </div>
     {filtered.map((d, i) => {
      const isArchived = d.status === "Archivé";
      return (
       <div
        key={d.id}
        style={{
         gridTemplateColumns: "2fr 90px 80px 130px 110px 100px",
         opacity: isArchived ? 0.7 : 1,
        }}
        className={[
         "grid px-4 py-3 gap-2 items-center",
         i < filtered.length - 1 ? "border-b border-border-col" : "",
        ].join(" ")}
       >
        <div className="flex items-center gap-2.5 min-w-0">
         <div
          className={[
           "w-8 h-8 rounded-[9px] flex items-center justify-center shrink-0",
           isArchived ? "bg-surf2" : "bg-accent-light",
          ].join(" ")}
         >
          <FileText
           size={14}
           color={isArchived ? "var(--subtle)" : "var(--accentT)"}
          />
         </div>
         <div className="min-w-0">
          <div className="text-sm font-bold text-text-col overflow-hidden text-ellipsis whitespace-nowrap">
           {d.title}
          </div>
          <div className="flex items-center gap-1.5">
           <span className="text-xs text-muted">{d.author}</span>
           {isArchived && (
            <span className="text-xs text-amber-text font-bold bg-amber-light px-1 rounded">
             Rétention active
            </span>
           )}
          </div>
         </div>
        </div>
        <span className="text-xs text-muted">{d.type}</span>
        <span className="font-mono text-xs text-muted">{d.ver}</span>
        <span className="text-xs text-muted">{d.date}</span>
        <StatusBadge status={d.status as StatusKey} />
        <div className="flex gap-1">
         <Button
          sm
          v="ghost"
          icon={<Eye size={12} />}
          aria-label={t.c.view}
         />
         {!isArchived && (
          <Button
           sm
           v="ghost"
           icon={<Edit size={12} />}
           aria-label={t.c.edit}
           onClick={() => setView("sop-editor")}
          />
         )}
         {!isArchived && (
          <Button
           sm
           v="ghost"
           icon={<History size={12} />}
           aria-label="Historique"
           onClick={() => setView("versions")}
          />
         )}
         {!isArchived && (
          <Button
           sm
           v="ghost"
           icon={<Archive size={12} />}
           aria-label={t.c.archive}
          />
         )}
        </div>
       </div>
      );
     })}
    </div>
   </Card>
  </div>
 );
}
```

Notice that we'll use i18n library for the tabs and the column names. And the filters are the SOPs states so it should be integrated in the model and in the database instead of being hard coded.

## Data structure

The document list will have a type as such:

```ts
enum Status = {
  Draft,
  Under_Revision,
  Published,
  Archived
};

export type DocumentList = {
  id: number,
  title: string,
  type: string, // should be an enum but we're still figuring that out
  status: Status,
  av: string,
  author: string,
  folder: String,
  date: Date,
  version: number, // it's better for now since hierarchical versionning can be technical
  tags: Array<string>,
  ref: string
}
```

Of course the document structure in the database will have way more fields (like contents for example, but this is for the next phase so don't worry about it)

## Architecture

This feature will be coded in the document slice and will have his own structure in the database (for the document).
The UI will be in the route sops/index.tsx
