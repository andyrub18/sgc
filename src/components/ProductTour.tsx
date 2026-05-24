import {
	CheckCircle,
	ClipboardList,
	FileText,
	FolderOpen,
	LayoutDashboard,
	Search,
} from "lucide-react";
import { useEffect } from "react";
import { m } from "#/paraglide/messages";
import type { SetView, ViewKey } from "../types";
import Button from "./Button";

type ProductTourProps = {
	step: number;
	onNext: () => void;
	onPrev: () => void;
	onSkip: () => void;
	onFinish: () => void;
	setView: SetView;
};

const TOUR = [
	{
		view: "dashboard",
		icon: <LayoutDashboard size={22} />,
		title: "Bienvenue sur SGC",
		desc: "SGC centralise le savoir de votre organisation — procédures, politiques, guides — en un endroit unique, structuré et gouverné. Chaque document est versionné, approuvé et traçable.",
	},
	{
		view: "repository",
		icon: <FolderOpen size={22} />,
		title: "Le Dépôt",
		desc: "Tous vos documents organisés en dossiers hiérarchiques personnalisables. Filtrez par catégorie, statut ou auteur. Uploadez PDF, Word, images ou liens externes.",
	},
	{
		view: "sops",
		icon: <FileText size={22} />,
		title: "Les SOPs",
		desc: "Créez et gérez vos Procédures Opérationnelles Standard avec un éditeur riche. Chaque SOP suit un cycle de vie complet : Brouillon → En révision → Publié → Archivé.",
	},
	{
		view: "workflow",
		icon: <ClipboardList size={22} />,
		title: "Workflow d'Approbation",
		desc: "Aucun document critique n'est publié sans validation formelle. Assignez des approbateurs, définissez des délais, approuvez ou rejetez avec commentaires. Traçabilité totale.",
	},
	{
		view: "search",
		icon: <Search size={22} />,
		title: "Recherche Avancée",
		desc: "Retrouvez n'importe quel document en quelques secondes. La recherche couvre les titres, contenus, tags et métadonnées de l'ensemble de votre base de connaissances.",
	},
	{
		view: "dashboard",
		icon: <CheckCircle size={22} />,
		title: "Vous êtes prêt",
		desc: "SGC est configuré pour votre organisation. Commencez par créer votre première procédure ou invitez votre équipe depuis Paramètres.",
		last: true,
	},
];

export default function ProductTour({
	step,
	onNext,
	onPrev,
	onSkip,
	onFinish,
	setView,
}: ProductTourProps) {
	const s = TOUR[step];

	useEffect(() => {
		if (s.view) setView(s.view as ViewKey);
	}, [s.view, setView]);

	return (
		<div className="fixed inset-0 z-2000 bg-black/88 flex items-center justify-center">
			<div className="bg-surf border border-border-col rounded-[20px] p-[30px_34px] max-w-107.5 w-[90vw] shadow-[0_40px_100px_rgba(0,0,0,.5)]">
				{/* Progress dots */}
				<div className="flex justify-between items-center mb-6">
					<div className="flex gap-1">
						{TOUR.map((tourStep, i) => (
							<div
								key={tourStep.title}
								style={{
									width: i === step ? 22 : 6,
									background:
										i === step
											? "var(--accent)"
											: i < step
												? "var(--green)"
												: "var(--border)",
								}}
								className="h-1.5 rounded-full transition-[width,background-color] duration-250"
							/>
						))}
					</div>
					<button
						type="button"
						onClick={onSkip}
						className="text-xs text-subtle bg-transparent border-none cursor-pointer font-sans"
					>
						{m.tour_skip()}
					</button>
				</div>

				{/* Icon */}
				<div className="w-13 h-13 rounded-[14px] bg-accent-light flex items-center justify-center mb-4.5">
					<span className="text-accent-text">{s.icon}</span>
				</div>

				{/* Step label */}
				<div className="text-xs font-extrabold text-accent tracking-[.09em] mb-1.5">
					{m.tour_step()} {step + 1} {m.tour_of()} {TOUR.length}
				</div>

				<div className="text-[19px] font-black text-text-col mb-2.5 tracking-tight">
					{s.title}
				</div>
				<div className="text-[13px] text-muted leading-[1.7] mb-6">
					{s.desc}
				</div>

				{/* Navigation */}
				<div className="flex justify-between items-center">
					<Button v="ghost" sm onClick={onPrev} disabled={step === 0}>
						{m.tour_prev()}
					</Button>
					{s.last ? (
						<Button onClick={onFinish}>{m.tour_finish()}</Button>
					) : (
						<Button onClick={onNext}>{m.tour_next()}</Button>
					)}
				</div>
			</div>
		</div>
	);
}
