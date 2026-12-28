const base =
	"min-h-11 w-full rounded-lg border border-border bg-surf px-3 text-sm text-text-col aria-invalid:border-red-text focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-accent-text";

/** A text field: a 44 px touch target (`docs/UI.md`), in the theme's colors. Its label, hint and error come from `Field`. */
export const inputClass = `${base} read-only:bg-surf2 read-only:text-muted`;

/** A `<select>`, the same. The browser counts it as read-only, whose look says that it can't be changed. */
export const selectClass = `${base} cursor-pointer`;
