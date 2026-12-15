#include "contracts.hpp"
#include <iostream>
#include <vector>
#include <iomanip>
int main(int argc,char** argv){
    if(argc!=5) return 2;
    std::string status="ok",stage="execution",diagnostic;
    std::optional<int> value;
    std::vector<std::string> trace;
    std::optional<Inputs> in;
    try {in=construct(argv[1],std::stoi(argv[3]),std::stoi(argv[4]));}
    catch(const InputError& e){status="reject-input";stage="construction";diagnostic=e.what();}
    if(in) try {value=execute(argv[1],argv[2],*in,[&](std::string s){trace.push_back(s);});}
    catch(const ArithmeticOverflow& e){status="overflow";diagnostic=e.what();}
    std::cout<<"{\"status\":"<<std::quoted(status)<<",\"stage\":"<<std::quoted(stage)<<",\"value\":"<<(value?std::to_string(*value):"null")<<",\"trace\":[";
    for(size_t i=0;i<trace.size();++i){if(i)std::cout<<',';std::cout<<std::quoted(trace[i]);}
    std::cout<<"],\"diagnostic\":";if(diagnostic.empty())std::cout<<"null";else std::cout<<std::quoted(diagnostic);std::cout<<"}\n";
}
