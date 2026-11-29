#!/usr/bin/env python3
"""TEST ONLY: let walletd's Amethyst (HD) wallet take externally split escrow keys.
env BCN_ESCROW_AMETHYST = <view_seed 64 hex> + 'S' + <spend secret 64 hex>   (full key)
                        | <view_seed 64 hex> + 'H' + <sH point 64 hex>       (view-only)
A dummy mnemonic is still needed to create the wallet file; its secrets are replaced."""
import sys
p = sys.argv[1] + "/src/Core/WalletHD.cpp"
s = open(p).read()
anchor = "\t\tm_view_secrets_signature    = generate_proof_H(m_spend_secret_key);\n"
assert s.count(anchor) == 1
inject = anchor + r'''		if (const char *esc = std::getenv("BCN_ESCROW_AMETHYST")) {  // bcn-p2p escrow PoC, TEST ONLY
			const std::string e(esc);
			invariant(e.size() == 129 && common::pod_from_hex(e.substr(0, 64), &m_view_seed), "BCN_ESCROW_AMETHYST: bad view_seed");
			const BinaryArray vk2       = m_view_seed.as_binary_array() | as_binary_array("view_key");
			m_view_secret_key           = hash_to_scalar(vk2.data(), vk2.size());
			const BinaryArray ak2       = m_view_seed.as_binary_array() | as_binary_array("view_key_audit");
			m_audit_key_base.secret_key = hash_to_scalar(ak2.data(), ak2.size());
			if (e[64] == 'S') {
				invariant(common::pod_from_hex(e.substr(65), &m_spend_secret_key), "BCN_ESCROW_AMETHYST: bad s");
				m_sH                     = to_bytes(crypto::H * m_spend_secret_key);
				m_view_secrets_signature = generate_proof_H(m_spend_secret_key);
			} else {
				invariant(common::pod_from_hex(e.substr(65), &m_sH), "BCN_ESCROW_AMETHYST: bad sH");
				invariant(key_in_main_subgroup(m_sH), "BCN_ESCROW_AMETHYST: sH not in main subgroup");
				m_spend_secret_key       = SecretKey{};
				m_view_secrets_signature = Signature{};
			}
		}
'''
s = s.replace(anchor, inject)
if "#include <cstdlib>" not in s:
    s = "#include <cstdlib>\n" + s
open(p, "w").write(s)
print("patched", p)
