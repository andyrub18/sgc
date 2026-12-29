import { lineSchema, optionalLineSchema } from "#/api/line-schema";

// The API's rules for a role (C2).

export const roleNameSchema = lineSchema(100);
export const roleDescriptionSchema = optionalLineSchema(500);
