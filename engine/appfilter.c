/*
 * Program filter for GoodbyeDPI, added by GhostDPI (not part of upstream GoodbyeDPI).
 *
 * GoodbyeDPI only sees packets, so --blacklist can select host names but not programs.
 * --app-list adds that: the connection of an outgoing request is looked up in the
 * Windows TCP table, which gives the owning process, whose executable name is compared
 * with the list. The lookup runs once per request (TLS ClientHello or HTTP header),
 * not once per packet.
 */
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0601
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <iphlpapi.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include "goodbyedpi.h"
#include "appfilter.h"

#define MAX_APPS 128
#define APP_NAME_SIZE 128
#define APP_PATH_SIZE 2048

static wchar_t apps[MAX_APPS][APP_NAME_SIZE];
static int apps_count = 0;

/* One executable name per line; '#' starts a comment. Returns FALSE if no name was read. */
int appfilter_load_list(const char *filename) {
    char line[512];
    FILE *fp = fopen(filename, "r");
    if (!fp)
        return FALSE;

    while (apps_count < MAX_APPS && fgets(line, sizeof(line), fp)) {
        char *name = line + strspn(line, " \t\xEF\xBB\xBF"); /* also skips an UTF-8 BOM */
        size_t len = strcspn(name, "#\r\n");
        while (len > 0 && (name[len - 1] == ' ' || name[len - 1] == '\t'))
            len--;
        name[len] = '\0';
        if (len > 0 && MultiByteToWideChar(CP_UTF8, 0, name, -1, apps[apps_count], APP_NAME_SIZE) > 0)
            apps_count++;
    }
    fclose(fp);
    printf("Loaded %d programs from file %s\n", apps_count, filename);
    return apps_count > 0;
}

static void *get_tcp_table(ULONG family) {
    DWORD size = 64 * 1024;
    /* the table can grow between two calls */
    for (int attempt = 0; attempt < 5; attempt++) {
        void *table = malloc(size);
        if (!table)
            return NULL;
        DWORD ret = GetExtendedTcpTable(table, &size, FALSE, family, TCP_TABLE_OWNER_PID_CONNECTIONS, 0);
        if (ret == NO_ERROR)
            return table;
        free(table);
        if (ret != ERROR_INSUFFICIENT_BUFFER)
            return NULL;
        size += 16 * 1024;
    }
    return NULL;
}

/* Returns 0 if the connection is not in the table. */
static DWORD find_owner(int is_ipv6, const void *remote_addr, uint16_t local_port, uint16_t remote_port) {
    DWORD pid = 0;
    void *table = get_tcp_table(is_ipv6 ? AF_INET6 : AF_INET);
    if (!table)
        return 0;

    if (is_ipv6) {
        const MIB_TCP6TABLE_OWNER_PID *t = table;
        for (DWORD i = 0; i < t->dwNumEntries; i++) {
            const MIB_TCP6ROW_OWNER_PID *row = &t->table[i];
            if ((uint16_t)row->dwLocalPort == local_port && (uint16_t)row->dwRemotePort == remote_port &&
                memcmp(row->ucRemoteAddr, remote_addr, sizeof(row->ucRemoteAddr)) == 0)
            {
                pid = row->dwOwningPid;
                break;
            }
        }
    }
    else {
        const MIB_TCPTABLE_OWNER_PID *t = table;
        for (DWORD i = 0; i < t->dwNumEntries; i++) {
            const MIB_TCPROW_OWNER_PID *row = &t->table[i];
            if ((uint16_t)row->dwLocalPort == local_port && (uint16_t)row->dwRemotePort == remote_port &&
                memcmp(&row->dwRemoteAddr, remote_addr, sizeof(row->dwRemoteAddr)) == 0)
            {
                pid = row->dwOwningPid;
                break;
            }
        }
    }
    free(table);
    return pid;
}

static int is_listed(DWORD pid) {
    static wchar_t path[APP_PATH_SIZE];
    DWORD len = APP_PATH_SIZE;
    int found = FALSE;
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process)
        return FALSE;

    if (QueryFullProcessImageNameW(process, 0, path, &len)) {
        const wchar_t *name = wcsrchr(path, L'\\');
        name = name ? name + 1 : path;
        for (int i = 0; i < apps_count && !found; i++) {
            /* ordinal: must not depend on the Windows language (Turkish I) */
            found = CompareStringOrdinal(name, -1, apps[i], -1, TRUE) == CSTR_EQUAL;
        }
    }
    CloseHandle(process);
    return found;
}

int appfilter_match(int is_ipv6, const void *remote_addr,
                    uint16_t local_port, uint16_t remote_port, int verbose) {
    DWORD pid = find_owner(is_ipv6, remote_addr, local_port, remote_port);
    int listed = pid && is_listed(pid);
    if (verbose) {
        printf("[APP] local port %hu, pid %lu: %s\n", ntohs(local_port), pid, listed ? "listed" : "not listed");
        fflush(stdout);
    }
    return listed;
}
