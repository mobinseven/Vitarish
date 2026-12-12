import { Card, Link } from "./publicComponents";
import type { SupportedLocale } from "@vitarish/localization";
import { publicHref } from "../../app/publicRoutes";
import styles from "./public-site.module.css";
import { teamCopy, teamPortraits, teamSection } from "./teamCopy";

export function Team({ locale, detailed }: { locale: SupportedLocale; detailed: boolean }) {
  const copy = teamCopy[locale];
  return (
    <section aria-label={copy.title} id={teamSection} className={`${styles.band} ${styles.alternate}`}>
      <div className={`${styles.container} ${styles.teamLayout}`}>
        <div>
          <h2>{copy.title}</h2>
          <p>{copy.intro}</p>
          {!detailed && <Link className={styles.more} href={`${publicHref(locale, "about")}#${teamSection}`}>{copy.more}</Link>}
        </div>
        <div className={styles.teamGrid}>
          {copy.people.map(({ name, role, expertise, bio }, index) => (
            <Card className={styles.card} key={name}>
              <img className={styles.portrait} src={teamPortraits[index].image} alt="" width={96} height={96} />
              <h3>{name}</h3>
              <p>{role}</p>
              <p>{detailed ? bio : expertise}</p>
            </Card>
          ))}
        </div>
      </div>
    </section>
  );
}
