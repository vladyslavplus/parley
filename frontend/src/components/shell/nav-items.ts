import {
  Building2,
  CheckSquare,
  Contact,
  House,
  Mail,
  Kanban,
  Palette,
  ReceiptText,
  Settings,
  type LucideIcon,
} from "lucide-react";

import { PERMISSIONS, type Permission } from "@/constants/permissions";
import { ROUTES } from "@/constants/routes";

export interface NavItemConfig {
  id: string;
  href: string;
  titleKey: string;
  icon: LucideIcon;
  permission?: Permission | null;
  section: "main" | "settings" | "dev";
}

export const MAIN_NAV_ITEMS: NavItemConfig[] = [
  {
    id: "home",
    href: ROUTES.app,
    titleKey: "sidebar.items.home",
    icon: House,
    permission: null,
    section: "main",
  },
  {
    id: "deals",
    href: ROUTES.deals,
    titleKey: "sidebar.items.deals",
    icon: Kanban,
    permission: PERMISSIONS.dealsRead,
    section: "main",
  },
  {
    id: "contacts",
    href: ROUTES.contacts,
    titleKey: "sidebar.items.contacts",
    icon: Contact,
    permission: PERMISSIONS.contactsRead,
    section: "main",
  },
  {
    id: "orders",
    href: ROUTES.orders,
    titleKey: "sidebar.items.orders",
    icon: ReceiptText,
    permission: PERMISSIONS.ordersRead,
    section: "main",
  },
  {
    id: "companies",
    href: ROUTES.companies,
    titleKey: "sidebar.items.companies",
    icon: Building2,
    permission: PERMISSIONS.companiesRead,
    section: "main",
  },
  {
    id: "tasks",
    href: ROUTES.tasks,
    titleKey: "sidebar.items.tasks",
    icon: CheckSquare,
    permission: PERMISSIONS.tasksRead,
    section: "main",
  },
  {
    id: "campaigns",
    href: ROUTES.campaigns,
    titleKey: "sidebar.items.campaigns",
    icon: Mail,
    permission: PERMISSIONS.campaignsRead,
    section: "main",
  },
];

export const SETTINGS_NAV_ITEMS: NavItemConfig[] = [
  {
    id: "settings",
    href: ROUTES.settingsProfile,
    titleKey: "sidebar.items.settings",
    icon: Settings,
    section: "settings",
  },
];

export const DEV_NAV_ITEMS: NavItemConfig[] = [
  {
    id: "tokens",
    href: ROUTES.devTokens,
    titleKey: "sidebar.items.tokens",
    icon: Palette,
    section: "dev",
  },
];
