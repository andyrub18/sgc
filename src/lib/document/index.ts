import { createServerFn } from "@tanstack/react-start";
import { getRequestHeaders } from "@tanstack/react-start/server";
import { and, asc, count, desc, eq, ilike } from "drizzle-orm";
import { db } from "#/db";
import { document, user } from "#/db/schema";
import { auth } from "#/integrations/better-auth/auth";
import type { StatusKey } from "#/types";

export type SortDir = "asc" | "desc";

export type GetDocumentsInput = {
	page: number;
	pageSize: number;
	status?: StatusKey;
	search?: string;
	sortBy?: "title" | "updatedAt" | "version" | "status";
	sortDir?: SortDir;
};

export type DocumentRow = {
	id: number;
	title: string;
	type: string;
	status: StatusKey;
	author: string;
	folder: string | null;
	version: number;
	tags: string[];
	ref: string | null;
	updatedAt: Date;
};

export type GetDocumentsResult = {
	rows: DocumentRow[];
	total: number;
	page: number;
	pageSize: number;
};

export const getDocuments = createServerFn({ method: "GET" })
	.inputValidator((input: GetDocumentsInput) => input)
	.handler(async ({ data }): Promise<GetDocumentsResult> => {
		const headers = getRequestHeaders();
		const session = await auth.api.getSession({ headers });
		if (!session) throw new Error("Unauthorized");

		const {
			page,
			pageSize,
			status,
			search,
			sortBy = "updatedAt",
			sortDir = "desc",
		} = data;
		const offset = (page - 1) * pageSize;

		const conditions = [];
		if (status) conditions.push(eq(document.status, status));
		if (search) conditions.push(ilike(document.title, `%${search}%`));

		const where = conditions.length > 0 ? and(...conditions) : undefined;

		const orderCol = (() => {
			switch (sortBy) {
				case "title":
					return document.title;
				case "version":
					return document.version;
				case "status":
					return document.status;
				default:
					return document.updatedAt;
			}
		})();
		const order = sortDir === "asc" ? asc(orderCol) : desc(orderCol);

		const [rows, [{ value: total }]] = await Promise.all([
			db
				.select({
					id: document.id,
					title: document.title,
					type: document.type,
					status: document.status,
					author: user.name,
					folder: document.folder,
					version: document.version,
					tags: document.tags,
					ref: document.ref,
					updatedAt: document.updatedAt,
				})
				.from(document)
				.innerJoin(user, eq(document.authorId, user.id))
				.where(where)
				.orderBy(order)
				.limit(pageSize)
				.offset(offset),
			db.select({ value: count() }).from(document).where(where),
		]);

		return {
			rows: rows.map((r) => ({ ...r, status: r.status as StatusKey })),
			total,
			page,
			pageSize,
		};
	});
