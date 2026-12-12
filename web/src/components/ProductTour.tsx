import { useNavigate } from "@tanstack/react-router";
import { Activity, CheckCircle, LayoutDashboard, Settings } from "lucide-react";
import { type ReactNode, useEffect, useState } from "react";
import type { Permission } from "#/features/session/permissions";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import Button from "./Button";

type ProductTourProps = {
	open: boolean;
	onClose: () => void;
	/** Whether the user holds a permission: a step shows only a page they can open. */
	can: (permission: Permission) => boolean;
};

type TourStep = {
	/** Its key: two steps show the dashboard. */
	id: string;
	path: "/dashboard" | "/audit" | "/settings";
	icon: ReactNode;
	title: () => string;
	desc: () => string;
	last?: boolean;
	permission?: Permission;
};

// One step per page in the nav. The steps for the repository, SOPs, approvals and search come back with their phases,
// and so do their messages (`tour_repository_*`, `tour_sops_*`, `tour_workflow_*`, `tour_search_*`).
const TOUR: TourStep[] = [
	{
		id: "welcome",
		path: "/dashboard",
		icon: <LayoutDashboard size={22} />,
		title: () => m.tour_dashboard_title(),
		desc: () => m.tour_dashboard_desc(),
	},
	{
		id: "audit",
		path: "/audit",
		icon: <Activity size={22} />,
		title: () => m.tour_audit_title(),
		desc: () => m.tour_audit_desc(),
		permission: "audit.read",
	},
	{
		id: "settings",
		path: "/settings",
		icon: <Settings size={22} />,
		title: () => m.tour_settings_title(),
		desc: () => m.tour_settings_desc(),
	},
	{
		id: "ready",
		path: "/dashboard",
		icon: <CheckCircle size={22} />,
		title: () => m.tour_ready_title(),
		desc: () => m.tour_ready_desc(),
		last: true,
	},
];

export default function ProductTour({ open, onClose, can }: ProductTourProps) {
	const steps = TOUR.filter(
		(tourStep) => tourStep.permission === undefined || can(tourStep.permission),
	);
	const [step, setStep] = useState(0);
	const navigate = useNavigate();

	const s = steps[step];

	useEffect(() => {
		if (open) {
			setStep(0);
		}
	}, [open]);

	useEffect(() => {
		if (open) {
			navigate({ to: s.path });
		}
	}, [open, s.path, navigate]);

	if (!open) return null;

	function handleNext() {
		setStep((prev) => Math.min(prev + 1, steps.length - 1));
	}

	function handlePrev() {
		setStep((prev) => Math.max(prev - 1, 0));
	}

	function handleFinishOrSkip() {
		onClose();
		navigate({ to: "/dashboard" });
	}

	return (
		<div className="fixed inset-0 z-2000 bg-black/88 flex items-center justify-center">
			{/* A modal dialog named by its step's title, for assistive technologies. */}
			<div
				role="dialog"
				aria-modal="true"
				aria-labelledby="tour-title"
				className="bg-surf border border-border rounded-[20px] p-[30px_34px] max-w-107.5 w-[90vw] shadow-[0_40px_100px_rgba(0,0,0,.5)]"
			>
				{/* Progress dots */}
				<div className="flex justify-between items-center mb-6">
					<div className="flex gap-1">
						{steps.map((tourStep, i) => (
							<div
								key={tourStep.id}
								style={{
									width: i === step ? 22 : 6,
									background:
										i === step
											? "var(--accentT)"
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
						onClick={handleFinishOrSkip}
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
				<div className="text-xs font-extrabold text-accent-text tracking-[.09em] mb-1.5">
					{m.tour_progress({
						step: formatNumber(step + 1, getLocale()),
						total: formatNumber(steps.length, getLocale()),
					})}
				</div>

				<div
					id="tour-title"
					className="text-[19px] font-black text-text-col mb-2.5 tracking-tight"
				>
					{s.title()}
				</div>
				<div className="text-[13px] text-muted leading-[1.7] mb-6">
					{s.desc()}
				</div>

				{/* Navigation */}
				<div className="flex justify-between items-center">
					<Button v="ghost" sm onClick={handlePrev} disabled={step === 0}>
						{m.tour_prev()}
					</Button>
					{s.last ? (
						<Button onClick={handleFinishOrSkip}>{m.tour_finish()}</Button>
					) : (
						<Button onClick={handleNext}>{m.tour_next()}</Button>
					)}
				</div>
			</div>
		</div>
	);
}
