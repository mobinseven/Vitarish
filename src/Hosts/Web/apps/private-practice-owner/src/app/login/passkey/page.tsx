"use client";

import { useSearchParams } from "next/navigation";
import { useSignInNavigation } from "../LoginFrame";
import { LoginPageCard, PasskeyButton } from "@vitarish/auth";
import { useLocalizedText } from "@/localization";
import { Routes } from "@/app/routes";

export default function PasskeyLoginPage() {
  const { t } = useLocalizedText();
  const searchParams = useSearchParams();
  const navigate = useSignInNavigation();

  return (
    <LoginPageCard
      returnUrlSearchParams={searchParams}
      title={t("auth.passkey.title")}
      subtitle={t("auth.passkey.subtitle")}
      skeletonHeight="128px"
      backHref={Routes.Login.Index}
    >
      <PasskeyButton navigate={navigate} returnUrlSearchParams={searchParams} />
    </LoginPageCard>
  );
}
