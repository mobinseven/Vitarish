"use client";

import { Button, Tooltip } from "@heroui/react";
import { useTheme } from "next-themes";

export function ThemeToggle({ label }: { label: string }) {
  const { resolvedTheme, setTheme } = useTheme();
  return (
    <Tooltip>
      <Button isIconOnly variant="ghost" aria-label={label} onPress={() => setTheme(resolvedTheme === "dark" ? "light" : "dark")}>
        <i aria-hidden="true" className="fa-light fa-circle-half-stroke" />
      </Button>
      <Tooltip.Content>{label}</Tooltip.Content>
    </Tooltip>
  );
}
