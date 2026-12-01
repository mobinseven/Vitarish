"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { Button, Tooltip } from "@heroui/react";
import { signInHrefReturningTo, useAuthSession } from "@vitarish/auth";
import {
  hostUrl, JourneyErrorState, JourneyGateCard, JourneyGateHeader,
  JourneyLoadingState, usePlatformHostClinics,
} from "@vitarish/journey";
import { HeaderIcon } from "@vitarish/ui";
import { carryNavigationTransition } from "@vitarish/ui/navigation";
import { navigationTransitionRuntime, navigationTransitionStates, useNavigationTransitionParticipant } from "@vitarish/ui/navigation-runtime";
import { Routes } from "@/app/routes";
import { useCreateClinicHref } from "@/features/onboarding/useCreateClinicHref";
import { useLocalizedText } from "@/localization";

export function DarmanWorkspaceSelection() {
  const { t } = useLocalizedText();
  const { isAuthenticated } = useAuthSession();
  const directory = usePlatformHostClinics(isAuthenticated);
  const clinics = directory.status === "platform-host" ? directory.clinics : undefined;
  const createHref = useCreateClinicHref(directory.status === "platform-host" ? directory.createUrl : null);
  const automaticClinic = clinics?.length === 1 ? clinics[0] : undefined;
  const clinicHost = directory.status === "clinic-host";
  const [failed, setFailed] = useState(false);
  const opening = useRef(false);
  const retriedDirectory = useRef(false);

  const openClinic = useCallback((hostname: string, automatic: boolean) => {
    if (opening.current || (automatic && !retriedDirectory.current && navigationTransitionRuntime()?.state === navigationTransitionStates.Failed)) return;
    const target = hostUrl(hostname, Routes.Login.Index);
    if (target.hostname !== hostname.toLowerCase() || target.origin === window.location.origin) {
      setFailed(true);
      return;
    }
    const destination = signInHrefReturningTo(Routes.Home, target.toString());
    opening.current = true;
    const href = carryNavigationTransition(destination);
    if (automatic) window.location.replace(href);
    else window.location.assign(href);
  }, []);

  useEffect(() => {
    if (automaticClinic) openClinic(automaticClinic.hostname, true);
  }, [automaticClinic, openClinic]);

  const pending = directory.status === "loading" || Boolean(automaticClinic);
  const hasFailed = failed || clinicHost || directory.status === "failed";
  useNavigationTransitionParticipant(pending && !hasFailed,
    hasFailed ? navigationTransitionStates.Failed : pending ? undefined : navigationTransitionStates.InteractionRequired);

  if (hasFailed) {
    return <JourneyErrorState onRetry={() => {
      if (directory.status === "failed") {
        retriedDirectory.current = true;
        directory.retry();
      } else {
        window.location.replace(signInHrefReturningTo(Routes.Home, Routes.Login.Index));
      }
    }} />;
  }

  if (pending) return <JourneyLoadingState />;

  return (
    <JourneyGateCard header={
      <div className="flex items-center gap-3">
        <HeaderIcon icon="grid-2" level="page" />
        <JourneyGateHeader title={t("workspaceSelection.title")} />
      </div>
    }>
      {clinics?.length ? (
        <ul className="flex flex-col items-start gap-3">
          {clinics.map(clinic => (
            <li key={clinic.hostname}>
              <Tooltip>
                <Button variant="secondary" onPress={() => openClinic(clinic.hostname, false)}>
                  <i className="fa-light fa-house-medical" aria-hidden="true" />
                  {clinic.name}
                </Button>
                <Tooltip.Content>{t("workspaceSelection.open", { clinic: clinic.name })}</Tooltip.Content>
              </Tooltip>
            </li>
          ))}
        </ul>
      ) : (
        <div className="flex flex-col items-start gap-4">
          <p className="text-muted">{t("workspaceSelection.empty")}</p>
          {createHref && (
            <Tooltip>
              <Button onPress={() => window.location.assign(createHref)}>
                <i className="fa-light fa-plus" aria-hidden="true" />
                {t("workspaceSelection.create")}
              </Button>
              <Tooltip.Content>{t("workspaceSelection.create")}</Tooltip.Content>
            </Tooltip>
          )}
        </div>
      )}
    </JourneyGateCard>
  );
}
