type AvatarProps = {
	av: string;
	sz?: number;
};

export default function Avatar({ av, sz = 32 }: AvatarProps) {
	return (
		<div
			style={{
				width: sz,
				height: sz,
				fontSize: sz * 0.34,
			}}
			className="rounded-full bg-accent-light text-accent-text flex items-center justify-center font-extrabold shrink-0 select-none"
		>
			{av}
		</div>
	);
}
