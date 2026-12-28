import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { ImportWizard } from "#/features/import/ImportWizard";
import { permissions, requirePermission } from "#/features/session/permissions";

export const Route = createFileRoute("/_main/organization/import")({
	beforeLoad: requirePermission(permissions.organizationImport),
	component: ImportWizard,
	errorComponent: PageError,
});
