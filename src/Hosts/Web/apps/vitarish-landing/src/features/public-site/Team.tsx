import { Link, Surface } from "./publicComponents";
import type { SupportedLocale } from "@vitarish/localization";
import { publicHref } from "../../app/publicRoutes";
import styles from "./public-site.module.css";
import { teamCopy, teamPortraits, teamSection } from "./teamCopy";

export function Team({ locale, detailed }: { locale: SupportedLocale; detailed: boolean }) {
  const copy = teamCopy[locale];
  return (
    <Surface role="region" aria-label={copy.title} id={teamSection} className={styles.surface}>
      <h2>{copy.title}</h2>
      <p>{copy.intro}</p>
      <div className={styles.teamGrid}>
        {copy.people.map(({ name, role, bio }, index) => (
          <div className={styles.teamMember} key={name}>
            <img className={styles.portrait} src={teamPortraits[index].image} alt="" width={104} height={104} loading="lazy" />
            <div>
              <h3>{name}</h3>
              <p>{role}</p>
              {detailed && <p className={styles.bio}>{bio}</p>}
            </div>
          </div>
        ))}
      </div>
      {!detailed && <Link href={`${publicHref(locale, "about")}#${teamSection}`}>{copy.more}</Link>}
    </Surface>
  );
}
