"use client";

import { WelcomeBackPill } from "./welcome-back-pill";
import { Button, Drawer, Dropdown, Link } from "@heroui/react";
import { useSyncExternalStore } from "react";
import styles from "./public-site.module.css";

type MenuLink = { href: string; label: string; current?: boolean };
const subscribe = () => () => {};
const clientSnapshot = () => true;
const serverSnapshot = () => false;

type PublicMenuProps = { label: string; links: MenuLink[] } & (
  { mobile?: false } | { mobile: true; closeLabel: string; rtl: boolean }
);

export function PublicMenu(props: PublicMenuProps) {
  const { label, links, mobile } = props;
  const hydrated = useSyncExternalStore(subscribe, clientSnapshot, serverSnapshot);
  const icon = <i className={mobile ? "fa-light fa-bars" : "fa-light fa-chevron-down"} aria-hidden="true" />;
  const nav = (
    <nav className={styles.mobileNav} aria-label={label}>
      {mobile && <WelcomeBackPill />}
      {links.map(({ href, label, current }) => (
        <Link key={href} href={href} aria-current={current ? "page" : undefined}>{label}</Link>
      ))}
    </nav>
  );

  if (!hydrated) {
    return (
      <details className={mobile ? styles.mobileMenu : styles.menu}>
        <summary title={label}>{label} {icon}</summary>
        <div className={styles.menuPanel}>{nav}</div>
      </details>
    );
  }

  if (props.mobile) {
    return (
      <div className={styles.mobileMenu}>
        <Drawer>
          <Drawer.Trigger aria-label={label}><span title={label}>{icon}</span></Drawer.Trigger>
          <Drawer.Backdrop>
            <Drawer.Content placement={props.rtl ? "left" : "right"}>
              <Drawer.Dialog>
                <Drawer.Header className={styles.drawerHeader}>
                  <Drawer.Heading>{label}</Drawer.Heading>
                  <Button slot="close" isIconOnly variant="ghost" aria-label={props.closeLabel}>
                    <span title={props.closeLabel}><i className="fa-light fa-xmark" aria-hidden="true" /></span>
                  </Button>
                </Drawer.Header>
                <Drawer.Body>{nav}</Drawer.Body>
              </Drawer.Dialog>
            </Drawer.Content>
          </Drawer.Backdrop>
        </Drawer>
      </div>
    );
  }

  return (
    <Dropdown>
      <Dropdown.Trigger className={styles.desktopTrigger}><span title={label}>{label} {icon}</span></Dropdown.Trigger>
      <Dropdown.Popover>
        <Dropdown.Menu aria-label={label}>
          {links.map(({ href, label, current }) => (
            <Dropdown.Item key={href} id={href} href={href} textValue={label} aria-current={current ? "page" : undefined}>
              {label}
            </Dropdown.Item>
          ))}
        </Dropdown.Menu>
      </Dropdown.Popover>
    </Dropdown>
  );
}
