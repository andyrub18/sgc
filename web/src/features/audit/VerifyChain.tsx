import { ShieldAlert, ShieldCheck } from "lucide-react";
import { errorMessage } from "#/api/error-messages";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type AuditChain, useVerifyChain } from "./queries";

// The problems verify reports for a broken link (F3).
const problems: Record<string, () => string> = {
	seq_gap: m.audit_problem_seq_gap,
	prev_hash_mismatch: m.audit_problem_prev_hash_mismatch,
	hash_mismatch: m.audit_problem_hash_mismatch,
};

/** **Verify chain**: checks the whole log's hash chain when the user asks (F3), and says what it found. */
export function VerifyChain() {
	const verify = useVerifyChain();

	return (
		<section className="flex flex-wrap items-start gap-3 rounded-xl border border-border bg-surf p-4">
			<button
				type="button"
				onClick={() => void verify.refetch()}
				disabled={verify.isFetching}
				className="inline-flex min-h-11 shrink-0 items-center gap-2 rounded-lg border border-border bg-surf2 px-4 text-sm font-bold text-text-col cursor-pointer hover:border-accent disabled:cursor-wait disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
			>
				<ShieldCheck size={16} aria-hidden="true" />
				{verify.isFetching ? m.audit_verifying() : m.audit_verify()}
			</button>
			<div role="status" className="min-w-0 flex-1 basis-60 text-sm">
				{!verify.isFetching &&
					(verify.isError ? (
						<p className="text-red-text">{errorMessage(verify.error)}</p>
					) : (
						verify.data && <ChainResult chain={verify.data} />
					))}
			</div>
		</section>
	);
}

function ChainResult({ chain }: { chain: AuditChain }) {
	const locale = getLocale();

	if (!chain.intact && chain.brokenLink) {
		const problem = problems[chain.brokenLink.problem];
		return (
			<div className="grid gap-1">
				<p className="flex items-center gap-1.5 font-bold text-red-text">
					<ShieldAlert size={16} aria-hidden="true" className="shrink-0" />
					{m.audit_broken({ seq: formatNumber(chain.brokenLink.seq, locale) })}
				</p>
				{problem && <p className="text-muted">{problem()}</p>}
			</div>
		);
	}

	return (
		<div className="grid gap-1">
			<p className="flex items-center gap-1.5 font-bold text-green-text">
				<ShieldCheck size={16} aria-hidden="true" className="shrink-0" />
				{m.audit_intact({
					count: formatNumber(chain.verifiedEntries, locale),
				})}
			</p>
			{/* Noted down, the head shows later whether the log was rewritten from some point on (ADR-0014). */}
			{chain.head && (
				<p className="text-muted">
					{m.audit_head({ seq: formatNumber(chain.head.seq, locale) })}{" "}
					<code className="break-all font-mono text-xs text-text-col">
						{chain.head.hash}
					</code>
				</p>
			)}
		</div>
	);
}
