/* Program filter for GoodbyeDPI, added by GhostDPI. See appfilter.c. */
#include <stdint.h>

int appfilter_load_list(const char *filename);

/* Ports and the remote address (4 or 16 bytes) are in network byte order, as in the packet. */
int appfilter_match(int is_ipv6, const void *remote_addr,
                    uint16_t local_port, uint16_t remote_port, int verbose);
